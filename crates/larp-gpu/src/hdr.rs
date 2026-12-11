//! HDR10 / scRGB presentation (`LARP_HDR=1`): queries the active Windows HDR
//! output via `IDXGIOutput6::GetDesc1` for `XDisplayTryEnableHdrMode` and
//! configures the swap chain color space + SMPTE ST.2086 HDR10 metadata.
//!
//! Ported from Darner (`host/hdr.rs`, GPL-3.0-or-later) and extended with
//! primary-monitor / high-performance-adapter discovery, bounded `MinLuminance`,
//! scRGB (`R16G16B16A16_FLOAT`) support, and `IDXGISwapChain4::SetHDRMetaData`.

use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};

use windows::Win32::Foundation::POINT;
use windows::Win32::Graphics::Dxgi::Common::{
    DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709, DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020,
    DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709, DXGI_FORMAT, DXGI_FORMAT_R10G10B10A2_UNORM,
    DXGI_FORMAT_R16G16B16A16_FLOAT,
};
use windows::Win32::Graphics::Dxgi::{
    CreateDXGIFactory1, CreateDXGIFactory2, DXGI_CREATE_FACTORY_FLAGS,
    DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, DXGI_HDR_METADATA_HDR10, DXGI_HDR_METADATA_TYPE_HDR10,
    DXGI_HDR_METADATA_TYPE_NONE, DXGI_OUTPUT_DESC1, IDXGIAdapter1, IDXGIFactory1, IDXGIFactory6,
    IDXGIOutput6, IDXGISwapChain3, IDXGISwapChain4,
};
use windows::Win32::Graphics::Gdi::{MONITOR_DEFAULTTOPRIMARY, MonitorFromPoint};
use windows::core::Interface;

pub(crate) const HDR_MODE_SDR: u32 = 0;
pub(crate) const HDR_MODE_PQ: u32 = 1;
pub(crate) const HDR_MODE_SCRGB: u32 = 2;

static HDR_ACTIVE: AtomicBool = AtomicBool::new(false);
static HDR_MODE: AtomicU32 = AtomicU32::new(HDR_MODE_SDR);

/// Whether HDR output was opted in via `LARP_HDR=1`.
pub fn hdr_enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        std::env::var_os("LARP_HDR").is_some_and(|v| v == "1")
            || std::env::var_os("DARNER_HDR").is_some_and(|v| v == "1")
    })
}

/// Whether the swap chain is currently presenting in HDR (PQ BT.2020 or scRGB).
pub fn hdr_active() -> bool {
    HDR_ACTIVE.load(Ordering::Relaxed)
}

/// Active swap chain HDR encoding: `0` = SDR, `1` = HDR10 PQ, `2` = scRGB FP16.
pub(crate) fn hdr_mode() -> u32 {
    HDR_MODE.load(Ordering::Relaxed)
}

/// SDR UI paper white brightness in nits on an HDR output (`LARP_HDR_PAPER_WHITE`, 80..=500, default 150).
pub fn paper_white() -> f32 {
    static NITS: OnceLock<f32> = OnceLock::new();
    *NITS.get_or_init(|| {
        std::env::var("LARP_HDR_PAPER_WHITE")
            .or_else(|_| std::env::var("DARNER_HDR_PAPER_WHITE"))
            .ok()
            .and_then(|s| s.trim().parse::<f32>().ok())
            .filter(|v| v.is_finite())
            .unwrap_or(150.0)
            .clamp(80.0, 500.0)
    })
}

fn collect_adapter_outputs(adapter: &IDXGIAdapter1, out: &mut Vec<DXGI_OUTPUT_DESC1>) {
    let mut i = 0u32;
    while let Ok(output) = unsafe { adapter.EnumOutputs(i) } {
        i += 1;
        if let Ok(output6) = output.cast::<IDXGIOutput6>()
            && let Ok(desc) = unsafe { output6.GetDesc1() }
            && desc.AttachedToDesktop.as_bool()
        {
            out.push(desc);
        }
    }
}

/// Queries attached outputs across DXGI adapters, preferring the primary monitor
/// and HDR10-capable outputs so multi-GPU/iGPU systems never pick a headless adapter.
fn output_desc() -> Option<DXGI_OUTPUT_DESC1> {
    let mut outputs = Vec::new();
    if let Ok(factory6) = unsafe { CreateDXGIFactory2::<IDXGIFactory6>(DXGI_CREATE_FACTORY_FLAGS(0)) } {
        let mut idx = 0u32;
        while let Ok(adapter) = unsafe {
            factory6.EnumAdapterByGpuPreference::<IDXGIAdapter1>(idx, DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE)
        } {
            idx += 1;
            collect_adapter_outputs(&adapter, &mut outputs);
        }
    }
    if outputs.is_empty()
        && let Ok(factory1) = unsafe { CreateDXGIFactory1::<IDXGIFactory1>() }
    {
        let mut idx = 0u32;
        while let Ok(adapter) = unsafe { factory1.EnumAdapters1(idx) } {
            idx += 1;
            collect_adapter_outputs(&adapter, &mut outputs);
        }
    }
    let primary = unsafe { MonitorFromPoint(POINT { x: 0, y: 0 }, MONITOR_DEFAULTTOPRIMARY) };
    // 1. Primary monitor already running HDR10
    if let Some(&d) = outputs.iter().find(|d| {
        d.Monitor == primary && d.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020
    }) {
        return Some(d);
    }
    // 2. Any attached HDR10 monitor (multi-monitor HDR setup)
    if let Some(&d) = outputs
        .iter()
        .find(|d| d.ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020)
    {
        return Some(d);
    }
    // 3. Fallback: primary monitor or first attached desktop output (for SDR diagnostic logging)
    outputs
        .iter()
        .find(|d| d.Monitor == primary)
        .copied()
        .or_else(|| outputs.into_iter().next())
}

/// Host display HDR luminance `[min, max, max_full_frame]` in nits when
/// `LARP_HDR=1` and the Windows display is in HDR mode.
pub fn display_info() -> Option<[f32; 3]> {
    static INFO: OnceLock<Option<[f32; 3]>> = OnceLock::new();
    *INFO.get_or_init(|| {
        if !hdr_enabled() {
            return None;
        }
        let Some(d) = output_desc() else {
            tracing::warn!("HDR: could not query DXGI output; falling back to SDR");
            return None;
        };
        tracing::info!(
            color_space = d.ColorSpace.0,
            raw_min_nits = d.MinLuminance,
            max_nits = d.MaxLuminance,
            max_full_nits = d.MaxFullFrameLuminance,
            "HDR display output queried via DXGI"
        );
        if d.ColorSpace != DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 {
            tracing::warn!(
                color_space = d.ColorSpace.0,
                "HDR: Windows display is not in HDR mode; falling back to SDR"
            );
            return None;
        }
        let override_min = std::env::var("LARP_HDR_MIN_NITS")
            .ok()
            .and_then(|v| v.trim().parse::<f32>().ok())
            .filter(|v| v.is_finite())
            .map(|n| n.clamp(0.0, 0.2));
        let override_max = std::env::var("LARP_HDR_MAX_NITS")
            .or_else(|_| std::env::var("DARNER_HDR_MAX_NITS"))
            .ok()
            .and_then(|v| v.trim().parse::<f32>().ok())
            .map(|n| n.clamp(200.0, 10_000.0));
        // Uncalibrated Windows EDID profiles can report MinLuminance = 0.0 or elevated
        // black floors (>= 0.2 nits) which crush near-black HDR calibration test steps.
        let min = if let Some(m) = override_min {
            m
        } else if d.MinLuminance > 0.0 && d.MinLuminance.is_finite() {
            d.MinLuminance.clamp(0.0001, 0.05)
        } else {
            0.001
        };
        let mut max = if d.MaxLuminance > 100.0 && d.MaxLuminance.is_finite() {
            d.MaxLuminance
        } else {
            1000.0
        };
        let mut max_full = if d.MaxFullFrameLuminance > 100.0 && d.MaxFullFrameLuminance.is_finite() {
            d.MaxFullFrameLuminance
        } else {
            max
        };
        if let Some(m) = override_max {
            max = m;
            max_full = max_full.min(m);
        }
        Some([min, max, max_full])
    })
}

/// Configures the swap chain color space and ST.2086 HDR metadata for HDR10 PQ
/// (`DXGI_FORMAT_R10G10B10A2_UNORM`) or scRGB (`DXGI_FORMAT_R16G16B16A16_FLOAT`).
pub(crate) fn apply_swap_chain(swap_chain: &IDXGISwapChain3, format: DXGI_FORMAT) {
    let info = display_info();
    let target_mode = if info.is_some() && format == DXGI_FORMAT_R10G10B10A2_UNORM {
        HDR_MODE_PQ
    } else if info.is_some() && format == DXGI_FORMAT_R16G16B16A16_FLOAT {
        HDR_MODE_SCRGB
    } else {
        HDR_MODE_SDR
    };
    let cs = match target_mode {
        HDR_MODE_PQ => DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020,
        HDR_MODE_SCRGB => DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709,
        _ => DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709,
    };
    let ok = unsafe { swap_chain.SetColorSpace1(cs) }.is_ok();
    let active_mode = if ok { target_mode } else { HDR_MODE_SDR };
    HDR_MODE.store(active_mode, Ordering::Relaxed);
    HDR_ACTIVE.store(active_mode != HDR_MODE_SDR, Ordering::Relaxed);

    if let Ok(sc4) = swap_chain.cast::<IDXGISwapChain4>() {
        if active_mode != HDR_MODE_SDR
            && let Some([min, max, max_full]) = info
        {
            let meta = DXGI_HDR_METADATA_HDR10 {
                // ITU-R BT.2020 primaries & D65 white point scaled by 50000.
                RedPrimary: [35400, 14600],
                GreenPrimary: [8500, 39850],
                BluePrimary: [6550, 2300],
                WhitePoint: [15635, 16450],
                MaxMasteringLuminance: (max.round() as u32).clamp(100, 10_000),
                MinMasteringLuminance: (min * 10_000.0).round() as u32,
                MaxContentLightLevel: (max.round() as u16).clamp(100, 10_000),
                MaxFrameAverageLightLevel: (max_full.round() as u16).clamp(50, 10_000),
            };
            let meta_bytes = unsafe {
                std::slice::from_raw_parts(
                    (&meta as *const DXGI_HDR_METADATA_HDR10).cast::<u8>(),
                    size_of::<DXGI_HDR_METADATA_HDR10>(),
                )
            };
            let _ = unsafe { sc4.SetHDRMetaData(DXGI_HDR_METADATA_TYPE_HDR10, Some(meta_bytes)) };
        } else {
            let _ = unsafe { sc4.SetHDRMetaData(DXGI_HDR_METADATA_TYPE_NONE, None) };
        }
    }

    if target_mode != HDR_MODE_SDR {
        if ok {
            let label = if target_mode == HDR_MODE_PQ { "HDR10 PQ BT.2020" } else { "scRGB FP16 BT.709" };
            tracing::info!(format = format.0, mode = label, "swap chain: HDR active");
        } else {
            tracing::warn!(format = format.0, "swap chain: SetColorSpace1(HDR) failed; presenting SDR");
        }
    }
}
