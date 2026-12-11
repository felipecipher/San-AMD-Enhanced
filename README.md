# San AMD-Enhanced

A beginner-friendly **Xbox Series X|S → Windows 10/11 x64 Direct3D 12 translation layer and native launcher**, forked from [`llama-spec/larp-amd-enhanced`](https://github.com/llama-spec/larp-amd-enhanced) (`GPL-3.0-or-later`) with an AMD Radeon–focused workflow, a lightweight Dark/Light WPF launcher (`SanLauncher.exe`), and a one-click `Setup.exe` installer.

> **Important Notice:** This repository and its releases are strictly a runtime, shader translator, and launcher. **No proprietary game files, saves, BIOS dumps, or copyrighted game assets are included.** You must supply your own legally obtained unpacked game files (`game_scarlett_master.exe` and data).

---

## 1. What San AMD-Enhanced Adds

### Native WPF Launcher (`SanLauncher.exe`) & One-Click Installer (`Setup.exe`)
- **Zero-Bloat Native UI:** Built with .NET Framework WPF (`csc.exe` — no Electron or WebView2 overhead), crisp at 4K DPI, with a live **Dark / Light Mode** toggle and matching Windows title bar theming.
- **One-Click Installer & Portable Build:** Non-admin Inno Setup installer (`San-AMD-Enhanced-<version>-Setup.exe`) installs to `%LOCALAPPDATA%\San-AMD-Enhanced`, creates Start Menu and optional Desktop shortcuts, preserves your `cache\` and `data\` folders on upgrades, and bundles required runtime dependencies (`D3D12Core.dll`, `SDL3.dll`, AMD FidelityFX DX12 DLLs, and compiled `.dxil` replacement shaders).
- **Play Tab Controls:**
  - **Console Profile Toggle:** Instant switch between **Xbox Series X** (`--console series-x`) and **Xbox Series S** (`--console series-s`).
  - **Output Resolution & FSR Quality Selector:** Shows live calculated **internal render resolutions** right next to every FSR quality preset (e.g., `Quality (2560x1440)`, `Balanced (2259x1270)` at 4K) while automatically detecting **`AMD FSR 4`** (on RDNA 4 GPUs) or **`AMD FSR 3.1`** from `bin\fsr\`.
  - **Ray Tracing Toggle (`RT ON` / `RT OFF`):** Direct Play-tab switch synced with `LARP_HW_RT`.
  - **FPS Cap, RDNA 4 Recommended Preset, & Crash Log Shortcut:** Apply recommended RX 9000 settings in one click or open `play.log` immediately if needed.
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
  - Searchable categories covering launcher flags, warmup/anti-stutter tuning, mouse/keyboard `controls.ini`, and all 102 AMD-compatible in-game `F10` `[picture]` / `[untested]` options synced two-way with `data\7952987A\settings.ini` (keeping any custom INI lines intact).

### Upstream Engine & RDNA Enhancements (`llama-spec/larp-amd-enhanced`)
Inherits the full upstream Rust runtime and RDNA optimization stack:
- **DXIL SSA Shader Optimizer (`crates/larp-shader`):** Loop-invariant code motion (`LICM`), hardware FP16/native ALU lowering, descriptor hoisting, and native `WaveSize(32)` metadata for high-VGPR Wave32 compute shaders (`LARP_NATIVE_WAVE32`).
- **89 Compiled 1:1 HLSL Replacement Shaders (`shaders/replace/`):** Compiled cleanly with `dxc.exe` (`-Dprecise=`, `strip_legacy_guards()`, fused `Load4`/`Load2` reads).
- **Smooth Frame Pacing & Low-Stutter Pipeline Handling (`crates/larp-gpu`, `crates/larp-hle`):** RDNA 4 `bvh_fences` optimization, async in-world PSO compilation (`LARP_COMPILE_ASYNC=1`), non-blocking worker PSO wait limits (`LARP_PIPELINE_WAIT_MS=1`), even frame pacing (`LARP_EVEN_PACING=1`), 4-worker parallel texture streaming, and gradual VRAM heap shedding + optional 8–10 GB Dynamic VRAM governor (`LARP_DYNAMIC_VRAM`).

---

## 2. System & Hardware Compatibility

| Component | Recommended / Supported |
|---|---|
| **GPU** | **AMD Radeon GPUs** — best tuned for **AMD Radeon RX 9000 Series (RDNA 4)** (`RX 9070 XT`, `RX 9070`, `RX 9060 XT`) with FSR 4 and RDNA 4 Wave32/BVH paths; also supports **AMD Radeon RX 7000 (RDNA 3)** and **RX 6000 (RDNA 2)** with FSR 3.1 *(D3D12 Feature Level `12_2` / Shader Model `6.6` + DXR `1.1`)*. |
| **VRAM** | **16 GB VRAM** recommended for **Series X** mode; **8–12 GB VRAM** recommended for **Series S** mode (or enable **Dynamic VRAM Governor** in Settings). |
| **CPU** | **Intel or AMD 64-bit CPU with AVX2 (`x86-64-v3`)** instruction set support *(e.g. Intel Core 4th Gen Haswell+ / AMD Ryzen 1000+ or newer; multi-core Zen 4/5 with 3D V-Cache ideal)*. |
| **RAM** | **16 GB** minimum (**32 GB** recommended). |
| **OS** | **Windows 10 / Windows 11 64-bit (`x64`)** — Windows 11 24H2 recommended with latest AMD Adrenalin drivers. |

---

## 3. Quick Start (For End Users)

1. **Download & Install**
   - Go to the [**Releases**](https://github.com/san7712/San-AMD-Enhanced/releases) page and download **`San-AMD-Enhanced-<version>-Setup.exe`** *(or the `-Portable.zip` archive if you prefer a portable folder)*.
   - Run `Setup.exe` (no administrator rights required) and launch **San AMD-Enhanced**.
2. **Select Your Game Folder (`Setup` Tab)**
   - Open the **Setup** tab, click **Select Game Directory**, and pick the root folder containing your legally obtained unpacked Xbox game files (`game_scarlett_master.exe` is detected recursively).
   - Verify the **Runtime Health Check** shows green checkmarks. If any DLLs are missing, click **Auto-Download Missing DLLs** and wait for it to finish.
3. **Import Existing Saves *(Optional, `Saves` Tab)***
   - If you already have saves from another installation, open **Saves** and use **Auto-Detect Global Saves** or **Import Save Folder Manually**.
   - The launcher automatically creates a backup first and imports both `saves\` and `storage\` safely.
4. **Warm Up Shaders & Play (`Play` Tab)**
   - Pick **Series X** or **Series S**, **Output Resolution**, **FSR Quality**, and **Ray Tracing (`ON` / `OFF`)** — or click **RDNA 4 Recommended Preset** for a tuned 4K RX 9000 profile.
   - Before your first session *(or after a driver/game update)*, click **Warm Up Shaders & Pipelines** and let it reach 100% (`A game window will open briefly during GPU compilation and close automatically when done`).
   - Click **PLAY GAME**! You can adjust additional `F10` graphics or launcher options anytime under **Settings** (synced two-way with `data\7952987A\settings.ini`).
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

# Build larp.exe + 89 compiled replacement .dxil shaders
cargo build --release -p larp

# Compile SanLauncher.exe with embedded icon
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warnaserror /utf8output `
  /win32icon:"launcher\app.ico" /out:"SanLauncher.exe" `
  /r:System.dll /r:System.Core.dll /r:"$fw\System.Drawing.dll" /r:System.Windows.Forms.dll `
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll `
  /r:"$fw\WPF\WindowsBase.dll" /r:"$fw\WPF\PresentationCore.dll" /r:"$fw\WPF\PresentationFramework.dll" /r:System.Xaml.dll `
  "launcher\SanLauncher.cs"
```

---

## 5. Credits & License

- **Upstream Translation Layer:** Built directly on **[`llama-spec/larp-amd-enhanced`](https://github.com/llama-spec/larp-amd-enhanced)**, which derives from **`larp`**, **[VIctory](https://github.com/Marvisak/VIctory)**, and **[MiniXS](https://github.com/Androtim/MiniXS)** community work.
- **License:** Licensed under the **GNU General Public License v3.0 or later (`GPL-3.0-or-later`)** — see [LICENSE](LICENSE).
- **Third-Party Runtime Components:** Installer releases and the in-app **Auto-Download Missing DLLs** feature fetch unmodified official redistributables with their respective license notices under `licenses\` / `bin\`:
  - Microsoft DirectX 12 Agility SDK (`1.620.2`)
  - SDL3 (`libsdl-org/SDL`)
  - AMD FidelityFX SDK (`GPUOpen-LibrariesAndSDKs/FidelityFX-SDK`)
