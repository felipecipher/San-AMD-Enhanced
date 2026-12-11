//! Minimap / HUD placement and scale, applied before HUD composition.
use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};

static EDGES: AtomicBool = AtomicBool::new(false);
static SCALE: AtomicU32 = AtomicU32::new(1.0f32.to_bits());
static HUD_ACTIVE: AtomicBool = AtomicBool::new(false);
static NATIVE_ACTIVE: AtomicBool = AtomicBool::new(false);

pub fn ask_placement(value: f64) {
    EDGES.store(value == 1.0, Ordering::Relaxed);
    refresh_active();
}

pub fn ask_scale(value: f64) {
    let value = if value.is_finite() { value.clamp(0.5, 1.5) as f32 } else { 1.0 };
    SCALE.store(value.to_bits(), Ordering::Relaxed);
    refresh_active();
}

/// `LARP_EXPERIMENTAL_VIRTUAL_HUD=1`: the experimental virtual HUD, read
/// once for the run. Every reader of the switch asks here, so all agree.
fn virtual_hud() -> bool {
    static VIRTUAL: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *VIRTUAL.get_or_init(|| {
        let value = std::env::var("LARP_EXPERIMENTAL_VIRTUAL_HUD").ok();
        virtual_hud_said(value.as_deref())
    })
}

fn virtual_hud_said(value: Option<&str>) -> bool {
    value.is_some_and(|v| v.trim() == "1")
}

fn compute_active(has_native: bool, virtual_on: bool, edges: bool, scale: f32) -> bool {
    has_native && !virtual_on && (edges || scale != 1.0)
}

/// Recomputes cached `NATIVE_ACTIVE` and `HUD_ACTIVE` flags so hot-path draw calls
/// exit in a single relaxed atomic load on standard 16:9.
pub(crate) fn refresh_active() {
    let has_native = larp_core::NATIVE_OUTPUT.get().is_some();
    NATIVE_ACTIVE.store(has_native, Ordering::Relaxed);
    let on = compute_active(
        has_native,
        virtual_hud(),
        EDGES.load(Ordering::Relaxed),
        f32::from_bits(SCALE.load(Ordering::Relaxed)),
    );
    HUD_ACTIVE.store(on, Ordering::Relaxed);
}

#[inline]
pub(crate) fn has_native_output() -> bool {
    NATIVE_ACTIVE.load(Ordering::Relaxed)
}

#[inline]
pub(crate) fn active() -> bool {
    HUD_ACTIVE.load(Ordering::Relaxed)
}

/// Virtual dimensions used for layout. A larger virtual surface makes the
/// authored UI proportionally smaller when the title maps it to the output.
/// The centered mode uses the 16:9 authored stage, while the edge mode
/// spans the actual output aspect ratio.
pub(crate) fn virtual_size(output: (u32, u32), edges: bool, scale: f32) -> Option<(u32, u32)> {
    let (width, height) = output;
    if width == 0 || height == 0 || !scale.is_finite() || !(0.5..=1.5).contains(&scale) {
        return None;
    }
    let base_height = 2160.0_f64 / f64::from(scale);
    let base_width = if edges {
        base_height * f64::from(width) / f64::from(height)
    } else {
        base_height * 16.0 / 9.0
    };
    if base_width > 16384.0 || base_height > 16384.0 {
        return None;
    }
    Some((base_width.round() as u32, base_height.round() as u32))
}

fn viewport_for(
    original: windows::Win32::Graphics::Direct3D12::D3D12_VIEWPORT,
    output: (u32, u32),
    edges_selected: bool,
    configured_scale: f32,
    minimap: bool,
) -> Option<windows::Win32::Graphics::Direct3D12::D3D12_VIEWPORT> {
    let (width, height) = output;
    let (stage_width, stage_height) = virtual_size((width, height), false, 1.0)?;
    // Clamp ratio to 1.0 so 16:10 outputs never push TopLeftX negative.
    let ratio = ((height as f32 * stage_width as f32) / (width as f32 * stage_height as f32)).min(1.0);
    let scale = if minimap { configured_scale } else { 1.0 };
    let edges = minimap && edges_selected;
    virtual_size((width, height), edges, scale)?;
    let left = if edges || u64::from(width) * 9 <= u64::from(height) * 16 {
        0.0
    } else {
        1920.0 * (1.0 - ratio)
    };
    Some(windows::Win32::Graphics::Direct3D12::D3D12_VIEWPORT {
        TopLeftX: left,
        TopLeftY: 2160.0 * (1.0 - scale),
        Width: 3840.0 * ratio * scale,
        Height: 2160.0 * scale,
        ..original
    })
}

pub(crate) fn viewport(
    original: windows::Win32::Graphics::Direct3D12::D3D12_VIEWPORT,
    minimap: bool,
) -> Option<windows::Win32::Graphics::Direct3D12::D3D12_VIEWPORT> {
    if !active() {
        return None;
    }
    let &output = larp_core::NATIVE_OUTPUT.get()?;
    viewport_for(
        original,
        output,
        EDGES.load(Ordering::Relaxed),
        f32::from_bits(SCALE.load(Ordering::Relaxed)),
        minimap,
    )
}

#[cfg(test)]
mod tests {
    use windows::Win32::Graphics::Direct3D12::D3D12_VIEWPORT;

    use super::{viewport_for, virtual_hud_said, virtual_size};

    /// cmd keeps the space in `set LARP_EXPERIMENTAL_VIRTUAL_HUD=1 && larp ...`.
    #[test]
    fn the_virtual_hud_switch_ignores_surrounding_whitespace() {
        for on in ["1", "1 ", " 1", "1\r\n"] {
            assert!(virtual_hud_said(Some(on)), "{on:?} turns it on");
        }
        for off in ["0", "", " ", "10", "on"] {
            assert!(!virtual_hud_said(Some(off)), "{off:?} leaves it off");
        }
        assert!(!virtual_hud_said(None));
    }

    #[test]
    fn virtual_dimensions_preserve_layout_across_aspects_and_scales() {
        assert_eq!(virtual_size((3440, 1440), false, 1.0), Some((3840, 2160)));
        assert_eq!(virtual_size((3440, 1440), true, 1.0), Some((5160, 2160)));
        assert_eq!(virtual_size((3440, 1440), true, 0.75), Some((6880, 2880)));
        assert_eq!(virtual_size((5120, 1440), true, 1.0), Some((7680, 2160)));
        assert_eq!(virtual_size((2560, 1440), true, 1.0), Some((3840, 2160)));
        assert_eq!(virtual_size((0, 1440), true, 1.0), None);
        assert_eq!(virtual_size((3440, 1440), true, f32::NAN), None);
        assert_eq!(virtual_size((16384, 360), true, 0.5), None);
    }

    #[test]
    fn viewport_clamps_non_ultrawide_top_left_x_and_centers_21_9() {
        let base = D3D12_VIEWPORT { TopLeftX: 0.0, TopLeftY: 0.0, Width: 3840.0, Height: 2160.0, MinDepth: 0.0, MaxDepth: 1.0 };
        let vp_16_10 = viewport_for(base, (1920, 1200), false, 0.75, true).unwrap();
        assert_eq!(vp_16_10.TopLeftX, 0.0);
        assert!((vp_16_10.Width - 2880.0).abs() < 1e-3);
        let vp_21_9_centered = viewport_for(base, (3440, 1440), false, 1.0, true).unwrap();
        assert!(vp_21_9_centered.TopLeftX > 0.0);
        let vp_21_9_edges = viewport_for(base, (3440, 1440), true, 1.0, true).unwrap();
        assert_eq!(vp_21_9_edges.TopLeftX, 0.0);
    }

    #[test]
    fn compute_active_is_off_for_16_9_and_default_ultrawide_until_edges_or_scale_set() {
        assert!(!super::compute_active(false, false, true, 0.75));
        assert!(!super::compute_active(true, false, false, 1.0));
        assert!(super::compute_active(true, false, true, 1.0));
        assert!(super::compute_active(true, false, false, 0.75));
        assert!(!super::compute_active(true, true, true, 0.75));
    }
}
