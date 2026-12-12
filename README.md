# San AMD-Enhanced

A beginner-friendly **Xbox Series X|S → Windows 10/11 x64 Direct3D 12 translation layer and native launcher**, forked from [`llama-spec/larp-amd-enhanced`](https://github.com/llama-spec/larp-amd-enhanced) (`GPL-3.0-or-later`) with an AMD Radeon–focused workflow, a lightweight Dark/Light WPF launcher (`SanLauncher.exe`), and a one-click `Setup.exe` installer.

> **Important Notice:** This repository and its releases are strictly a runtime, shader translator, and launcher. **No proprietary game files, saves, BIOS dumps, or copyrighted game assets are included.** You must supply your own legally obtained unpacked game files (`game_scarlett_master.exe` and data).

---

## v1.2.0 Milestone — Vice City 30–40+ FPS CPU & RT Overhaul

**Headline Achievement:** **30–40+ FPS in heavy downtown Vice City** on **AMD RDNA 2 / RDNA 3 / RDNA 4** GPUs with smooth, flat frametimes and **100% visual parity** — zero resolution-scaling cheats, zero LOD or mip downgrades, and zero draw-distance, traffic, or NPC culling.

### Key v1.2.0 Engine Breakthroughs
- **RAGE 9 CPU & Subrender Overhaul:** `rage_opt` host-side fast paths, 4-way subrender command split, Dynamic LPT EMA worker hoisting, and RT phase 78 priority boost to eliminate main-thread and worker bottlenecks in dense city scenes.
- **Lock-Free Memory & Streaming Pipeline:** 3-level pagetable, Dekker `ReaderSlot` synchronization, VEH `write_in_place` page-watch handling, thread-affine `Home<T>` allocators, UploadPool v2, and a 64 MiB write-combined (WC) LRU cache.
- **Parallel Ray Tracing & AMD-Safe Barriers:** Multi-threaded RT BLAS/TLAS construction paired with AMD-safe sorted D3D12 Enhanced Barriers and smart indirect dispatch splitting.
- **Lock-Free ReBAR Heapfeed:** Direct Resizable BAR / AMD SAM GPU heap feeding with automatic fallback for 8 GB VRAM cards and non-ReBAR systems.
- **Deterministic Fat LTO Build (No PGO):** Shipped strictly with `lto = "fat"`, `codegen-units = 1`, and `-Ctarget-cpu=x86-64-v3` (AVX2/FMA/BMI2) — PGO is intentionally excluded to eliminate profile-induced frametime variance.
- **All v1.1.0 AMD Guardrails Intact:** Dynamic VRAM Governor (Stages 1–4), 64 MiB mip reaper budget, `LARP_HW_RT=0` toggle, Order #3 AMD hang fix, AVX2/BMI2 BCPack texture decoding, and Even Frame Pacing (`LARP_EVEN_PACING=1`).

### Troubleshooting Environment Switches (v1.2.0)
All three v1.2.0 scheduling optimizations are **enabled by default (`1`)**. Set any of the following environment variables to `0` if you need to isolate behavior while troubleshooting:

| Environment Variable | Default | Purpose |
|---|---|---|
| `LARP_RAGE_OPT=0` | `1` (ON) | Disables RAGE 9 CPU/subrender `rage_opt` fast paths. |
| `LARP_LPT_DYNAMIC_POP=0` | `1` (ON) | Disables Dynamic LPT EMA worker hoisting in subrender queues. |
| `LARP_RT_PHASE_BOOST=0` | `1` (ON) | Disables the RT phase 78 worker priority boost. |

### Known Issues & Roadmap (`v1.2.1+`)
We are fully aware of community-reported bugs and missing features and will begin tackling them immediately after `v1.2.0` (starting in `v1.2.1+`). We prioritized shipping this downtown Vice City CPU/RT performance breakthrough first so AMD Radeon players can enjoy smooth framerates right away.

---

## 1. What San AMD-Enhanced Adds

### Native WPF Launcher (`SanLauncher.exe`) & One-Click Installer (`Setup.exe`)
- **Zero-Bloat Native UI:** Built with .NET Framework WPF (`csc.exe` — no Electron or WebView2 overhead), crisp at 4K DPI, with **System / Dark / Light** themes and native Windows 10/11 titlebar sync, plus a bespoke multi-resolution Obsidian-Crimson application icon.
- **One-Click Installer & Portable Build:** Non-admin Inno Setup installer (`San-AMD-Enhanced-<version>-Setup.exe`) installs to `%LOCALAPPDATA%\San-AMD-Enhanced`, creates Start Menu and optional Desktop shortcuts, preserves your `cache\` and `data\` folders on upgrades, and bundles required runtime dependencies (`D3D12Core.dll`, `SDL3.dll`, AMD FidelityFX DX12 DLLs, and compiled `.dxil` replacement shaders).
- **Fail-Closed Auto-Updater:** Checks GitHub Releases automatically (toggleable), cross-verifies downloaded installers and portable ZIPs against `SHA256SUMS.txt` and GitHub release digests (failing closed on any mismatch or active game/warmup session), and upgrades cleanly while preserving saves, settings, and shader caches.
- **Play Tab Controls:**
  - **Console Profile Toggle:** Instant switch between **Xbox Series X** (`--console series-x`) and **Xbox Series S** (`--console series-s`).
  - **Output Resolution & FSR Quality Selector:** Shows live calculated **internal render resolutions** right next to every FSR quality preset (e.g., `Quality (2560x1440)`, `Balanced (2259x1270)` at 4K) while automatically detecting **`AMD FSR 4`** (on RDNA 4 GPUs) or **`AMD FSR 3.1`** from `bin\fsr\`.
  - **Ray Tracing Toggle (`RT ON` / `RT OFF`):** Direct Play-tab switch synced with `LARP_HW_RT`.
  - **Skip Intro Videos (`-skipToIIS`):** Quick toggle on Play and Settings to jump straight past intro sequences.
  - **FPS Cap, `Apply Recommended` Multi-GPU Presets, & `Smart Crash Log Reader`:** Auto-tunes resolution, console mode, FSR backend, and VRAM guardrails for your detected GPU (RDNA 4 / RDNA 3 / RDNA 2 / Intel Arc / NVIDIA) in one click, and diagnoses crashes/stalls directly in the built-in **Smart Crash Log Reader**.
- **Shader & Pipeline Warmup (`Progress Bar + ETA`):**
  - Precompiles D3D12 pipelines into `cache\` upfront (`LARP_PIPELINE_HOLD=all`) with live `Pipelines completed: X / Y (Z%)`, elapsed time, smoothed **Estimated Time Remaining (ETA)**, and configurable **Shader Compile Threads** (`LARP_PRELOAD_THREADS`) so lower-core CPUs stay responsive.
  - *(During compilation, a game window opens briefly and closes automatically when warmup completes.)*
- **Setup Tab & Auto-Downloader:**
  - Automatically scans recursively for `game_scarlett_master.exe` inside your selected folder.
  - Live green/amber/red **Runtime Health Check** for `bin\larp.exe`, Microsoft D3D12 Agility SDK `1.620.2`, `.dxil` replacement shaders, AMD FidelityFX DLLs, and `bin\SDL3.dll`.
  - **Auto-Download Missing DLLs** button downloads and extracts only missing official runtime DLLs asynchronously with a progress bar and saves third-party licenses into `licenses\`.
  - One-click **Clear Shader Cache** (with confirmation) and install folder shortcut.
- **Safe Save Manager (`Saves` Tab):**
  - Timestamped one-click **Backup Saves** and **Restore Latest** for `data\7952987A` (copying both `saves\` and `storage\` together).
  - **Auto-Detect Global Saves** and **Import Save Folder Manually** — always creates an automatic safety backup first and skips incompatible `settings.ini` files.
- **Full Two-Way `F10` & Runtime Settings (`Settings` Tab):**
  - Searchable categories covering launcher flags, a collapsible **Advanced Engine Tuning** panel (warmup/anti-stutter, BVH fences, Dynamic VRAM Governor, watchdog/DRED toggles), mouse/keyboard `controls.ini`, and all 102 AMD-compatible in-game `F10` `[picture]` / `[untested]` options synced two-way with `data\7952987A\settings.ini` (keeping any custom INI lines intact).

### Engine, CPU/RT & RDNA Enhancements
Combines upstream RDNA translation work with audited CPU, streaming, and ray-tracing breakthroughs adapted for AMD stability:
- **DXIL SSA Shader Optimizer (`crates/larp-shader`):** Loop-invariant code motion (`LICM`), hardware FP16/native ALU lowering, descriptor hoisting, bounds safety, and native `WaveSize(32)` metadata for high-VGPR Wave32 compute shaders (`LARP_NATIVE_WAVE32`, automatically set to `0` on Intel Arc GPUs to prevent GRF register spilling).
- **89 Compiled 1:1 HLSL Replacement Shaders (`shaders/replace/`):** Compiled cleanly with `dxc.exe` (`-Dprecise=`, `strip_legacy_guards()`, fused `Load4`/`Load2` reads).
- **RAGE 9 CPU, Lock-Free Streaming & Parallel RT (`crates/larp-gpu`, `crates/larp-hle`):** Deterministic Fat LTO (`codegen-units=1`, `-Ctarget-cpu=x86-64-v3`, no PGO) runtime with `rage_opt` 4-way subrender split, Dynamic LPT EMA worker hoisting, RT phase 78 boost, 3-level pagetable + Dekker `ReaderSlot` + VEH `write_in_place`, thread-affine `Home<T>` allocators, UploadPool v2 + 64 MiB WC LRU, lock-free ReBAR heapfeed (with 8 GB/non-ReBAR fallback), parallel RT BLAS/TLAS builds, and AMD-safe sorted barriers.
- **AMD Stability & Frame-Pacing Guardrails:** Order #3 AMD hang fix, AVX2/BMI2 BCPack decoding, RDNA 4 `bvh_fences` optimization, async in-world PSO compilation (`LARP_COMPILE_ASYNC=1`), non-blocking worker PSO wait limits (`LARP_PIPELINE_WAIT_MS=1`), even frame pacing enabled by default (`LARP_EVEN_PACING=1`), Dynamic VRAM Governor Stages 1–4 (`LARP_DYNAMIC_VRAM`) with a 64 MiB mip reaper budget, and dynamic `LARP_KEPT_MIPS_MB` ceilings (`128..256 MiB` on `<11 GiB` VRAM, `128..512 MiB` on `>=11 GiB` VRAM).

---

## 2. System & Hardware Compatibility

| Component | Recommended / Supported |
|---|---|
| **GPU** | **AMD Radeon GPUs** — best tuned for **AMD Radeon RX 9000 Series (RDNA 4)** (`RX 9070 XT`, `RX 9070`, `RX 9060 XT`) with FSR 4 and RDNA 4 Wave32/BVH paths; also supports **AMD Radeon RX 7000 (RDNA 3)**, **RX 6000 (RDNA 2)** with FSR 3.1, and **Intel Arc** (automatic `LARP_NATIVE_WAVE32=0` guardrail) *(D3D12 Feature Level `12_2` / Shader Model `6.6` + DXR `1.1`)*. |
| **VRAM** | **16 GB VRAM** recommended for **Series X** mode (`LARP_KEPT_MIPS_MB` auto-capped `128..512 MiB` on `>=11 GiB`); **8–10 GB VRAM** supported via **Series S** mode, automatic **Dynamic VRAM Governor (Stages 1–4)**, and automatic non-ReBAR / 8 GB heapfeed fallback. |
| **CPU** | **Intel or AMD 64-bit CPU with `x86-64-v3` (AVX2 / FMA / BMI2)** instruction set support *(e.g. Intel Core 4th Gen Haswell+ / AMD Ryzen 1000+ or newer; multi-core Zen 4/5 with 3D V-Cache ideal)*. |
| **RAM** | **16 GB** minimum (**32 GB** recommended). |
| **OS** | **Windows 10 / Windows 11 64-bit (`x64`)** — Windows 11 24H2 recommended with latest AMD Adrenalin drivers. |

---

## 3. Quick Start (For End Users)

1. **Download & Install**
   - Go to the [**Releases**](https://github.com/san7712/San-AMD-Enhanced/releases) page and download **`San-AMD-Enhanced-<version>-Setup.exe`** *(or the `-Portable.zip` archive if you prefer a portable folder)*.
   - Run `Setup.exe` (no administrator rights required) and launch **San AMD-Enhanced**.
2. **Select Your Game Folder (`Setup` Tab)**
   - Open the **Setup** tab, click **Select Game Folder** (or **Browse...**), and pick the root folder containing your legally obtained unpacked Xbox game files (`game_scarlett_master.exe` is detected recursively).
   - Verify the **Runtime Health Check** shows green checkmarks. If any DLLs are missing, click **Auto-Download Missing DLLs** and wait for it to finish.
3. **Import Existing Saves *(Optional, `Saves` Tab)***
   - If you already have saves from another installation, open **Saves** and use **Auto-Detect Global Saves** or **Import Save Folder Manually**.
   - The launcher automatically creates a backup first and imports both `saves\` and `storage\` safely.
4. **Warm Up Shaders & Play (`Play` Tab)**
   - Pick **Series X** or **Series S**, **Output Resolution**, **FSR Quality**, and **Ray Tracing (`ON` / `OFF`)** — or click **Apply Recommended** to auto-configure the best preset for your detected GPU and VRAM.
   - Optionally enable **Skip Intro Videos** (`-skipToIIS`) to jump straight past opening logos.
   - Before your first session *(or after a driver/game update)*, click **Shader Warmup** (or **Warm Up Shaders & Pipelines** in Setup) and let it reach 100% (`A game window will open briefly during GPU compilation and close automatically when done`).
   - Click **Play GTA VI**! You can adjust additional `F10` graphics options or expand **Advanced Engine Tuning** anytime under **Settings** (synced two-way with `data\7952987A\settings.ini`), or inspect issues with the built-in **Smart Crash Log Reader**.
   - **Native HDR10 (`LARP_HDR`):** Enable Windows HDR first, then turn on **Native HDR10 Output (`LARP_HDR`)** under **Settings**.
     In-game, open **Settings > Display > HDR Calibration** and adjust the **Paper White** slider by one step to activate HDR.

---

## 4. Building from Source (Developers)

### Prerequisites
- Windows 10/11 x64
- Rust toolchain matching [`rust-toolchain.toml`](rust-toolchain.toml) (`rustc 1.98.1` + `x86_64-pc-windows-msvc`)
- Visual Studio 2022 C++ Build Tools (MSVC x64) + Windows 10/11 SDK (`dxc.exe`)
- Built-in Windows `.NET Framework 4.x` (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`)
- Optional: [Inno Setup 6.3+](https://jrsoftware.org/isinfo.php) to compile `installer\setup.iss`

### Commands
```powershell
# Run core unit tests
cargo test -p larp-gpu --lib
cargo test -p larp-hle --lib
cargo test -p larp-shader --lib

# Build deterministic Fat LTO x86-64-v3 larp.exe + 89 compiled replacement .dxil shaders (NO PGO)
$env:CARGO_PROFILE_RELEASE_LTO = "fat"
$env:CARGO_PROFILE_RELEASE_CODEGEN_UNITS = "1"
cargo build --release -p larp

# Compile SanLauncher.exe with embedded icon
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warnaserror /utf8output `
  /win32icon:"launcher\app.ico" /out:"launcher\SanLauncher.exe" `
  /r:System.dll /r:System.Core.dll /r:"$fw\System.Drawing.dll" /r:System.Windows.Forms.dll `
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll `
  /r:"$fw\WPF\WindowsBase.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\PresentationFramework.dll" /r:System.Xaml.dll `
  "launcher\SanLauncher.cs"
```

---

## 5. Credits & License

- **Upstream Translation Layer & Engine Breakthroughs:**
  - Built directly on **[`llama-spec/larp-amd-enhanced`](https://github.com/llama-spec/larp-amd-enhanced)**, which derives from **`larp`**, **[VIctory](https://github.com/Marvisak/VIctory)**, and **[MiniXS](https://github.com/Androtim/MiniXS)** community work.
  - Special credit to **upstream & the LarpCeption developers** for the core RAGE 9 CPU/subrender, lock-free 3-level pagetable/streaming, ReBAR heapfeed, and parallel RT breakthroughs audited and adapted here for AMD Radeon stability.
- **License:** Licensed under the **GNU General Public License v3.0 or later (`GPL-3.0-or-later`)** — see [LICENSE](LICENSE).
- **Third-Party Runtime Components:** Installer releases and the in-app **Auto-Download Missing DLLs** feature fetch unmodified official redistributables with their respective license notices under `licenses\` / `bin\`:
  - Microsoft DirectX 12 Agility SDK (`1.620.2`)
  - SDL3 (`libsdl-org/SDL`)
  - AMD FidelityFX SDK (`GPUOpen-LibrariesAndSDKs/FidelityFX-SDK`)
