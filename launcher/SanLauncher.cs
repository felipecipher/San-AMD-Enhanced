using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

public sealed class F10Option
{
    public readonly string Section;
    public readonly string Key;
    public readonly string Group;
    public readonly string Label;
    public readonly string[] Choices;

    public F10Option(string section, string key, string group, string label, string[] choices)
    {
        Section = section;
        Key = key;
        Group = group;
        Label = label;
        Choices = choices;
    }
}

public sealed class ComboChoice
{
    public readonly string RawValue;
    public readonly string DisplayText;

    public ComboChoice(string rawValue, string displayText)
    {
        RawValue = rawValue;
        DisplayText = displayText;
    }

    public override string ToString()
    {
        return DisplayText;
    }
}

internal sealed class Win32Owner : System.Windows.Forms.IWin32Window
{
    private readonly IntPtr handle;

    public Win32Owner(IntPtr hwnd)
    {
        handle = hwnd;
    }

    public IntPtr Handle
    {
        get { return handle; }
    }
}

public class SanLauncherWindow : Window
{
    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

    private readonly string baseDir;
    private readonly string cfgPath;
    private readonly string settingsIniPath;

    // Detected GPU metadata
    private string detectedGpuName = "DirectX 12 GPU";
    private int detectedVendorId = 0;
    private int detectedDeviceId = 0;

    // Theme state
    private bool darkMode = true;
    private Button btnThemeToggle;

    // Launcher config state
    private string gameDir = "";
    private string gameExe = "";
    private string consoleMode = "series-x";
    private string fpsCap = "60";
    private string displayMode = "borderless";
    private string psoWait = "1";
    private string preloadThreads = "Auto";
    private string streamBudget = "Auto";
    private string promptStyle = "auto";
    private string controlsMode = "auto";
    private string bvhFences = "Auto";
    private bool hwRt = true;
    private bool hdrEnabled = false;
    private bool evenPacing = true;
    private bool asyncCompile = true;
    private bool holdAll = true;
    private bool skipEmpty = true;
    private bool dynamicVram = false;
    private bool perfOverlay = false;
    private bool dredEnabled = false;
    private bool disableWatchdog = false;
    private bool silentAdvisor = false;

    // Two-way synced controls.ini values
    private string mouseSensitivity = "1.0";
    private bool mouseInvertY = false;
    private bool wheelInvert = false;
    private bool vehicleAutoCenter = true;

    // Two-way synced F10 settings (data\7952987A\settings.ini)
    private readonly Dictionary<string, string> f10Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ComboBox> f10Combos = new Dictionary<string, ComboBox>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> unknownIniEntries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private DateTime lastIniWriteUtc = DateTime.MinValue;
    private bool suppressSync = false;

    // Warmup state & smoothed ETA tracking
    private Process warmupProcess = null;
    private bool warmupRunning = false;
    private bool warmupCountingBlobs = false;
    private readonly object warmupLock = new object();
    private DispatcherTimer warmupTimer = null;
    private DateTime warmupStartUtc;
    private DateTime warmupLastSampleUtc;
    private long warmupStartBlobs = 0;
    private long warmupLastBlobs = 0;
    private long warmupCurrentDone = 0;
    private long warmupTotalTarget = 60000;
    private double warmupSmoothedRate = 0.0;

    // Auto-download DLL state
    private bool dllDownloadRunning = false;

    // Navigation & pages
    private readonly Dictionary<string, Border> navItems = new Dictionary<string, Border>();
    private readonly Dictionary<string, UIElement> pages = new Dictionary<string, UIElement>();
    private ContentControl pageHost;
    private TextBlock lblSidebarStatus;
    private Border dotSidebarStatus;
    private string activeTab = "Play";

    // Play page controls
    private TextBlock lblPlaySummary;
    private TextBlock lblPlayGameStatus;
    private TextBlock lblPlayCache;
    private TextBlock lblPlayFeedback;
    private TextBlock lblPlayFsrBadge;
    private Border pillPlayFsrBadge;
    private readonly List<Button> playConsoleBtns = new List<Button>();
    private readonly List<Button> playRtBtns = new List<Button>();
    private ComboBox cmbQuickRes;
    private ComboBox cmbQuickFsr;
    private ComboBox cmbQuickFps;
    private Button btnPlayWarmup;
    private Border cardPlayWarmup;
    private ProgressBar pbPlayWarmup;
    private TextBlock lblPlayWarmupStatus;
    private TextBlock lblPlayWarmupEta;
    private long? cachedCacheMb = null;
    private bool cacheScanRunning = false;

    // Setup page controls
    private TextBox txtGameDir;
    private TextBlock lblResolvedExe;
    private StackPanel pnlChecks;
    private TextBlock lblSetupCacheSize;
    private TextBlock lblSetupFeedback;
    private ComboBox cmbSetupThreads;
    private Button btnSetupWarmup;
    private ProgressBar pbSetupWarmup;
    private TextBlock lblSetupWarmupStatus;
    private TextBlock lblSetupWarmupEta;
    private TextBox txtWarmupLog;
    private Button btnDownloadDlls;
    private ProgressBar pbDllDownload;
    private TextBlock lblDllDownloadStatus;

    // Saves page controls
    private TextBlock lblSaveStatus;
    private TextBlock lblBackupCount;
    private TextBlock lblSaveFeedback;

    // Settings page controls
    private readonly Dictionary<string, Button> settingsCatBtns = new Dictionary<string, Button>();
    private StackPanel pnlSettingsContent;
    private TextBox txtSettingsSearch;
    private string activeSettingsGroup = "Launcher & Warmup";

    // Choice tables matching crates/larp-game/src/settings.rs (strictly AMD / non-NVIDIA)
    private static readonly string[] Qual4 = new string[] { "default", "low", "medium", "high", "ultra" };
    private static readonly string[] OffOn = new string[] { "default", "off", "on" };
    private static readonly string[] Dist7 = new string[] { "default", "0.25", "0.5", "0.75", "1", "1.5", "2", "4" };
    private static readonly string[] Zero3 = new string[] { "default", "0", "1", "2", "3" };
    private static readonly string[] Zero4 = new string[] { "default", "0", "1", "2", "3", "4" };
    private static readonly string[] Gamma31 = BuildRangeChoices(0, 30);
    private static readonly string[] FpsChoices = new string[] { "Default (F10)", "30", "40", "45", "60", "120", "240" };
    private static readonly string[] PreloadThreadChoices = new string[] { "Auto", "low", "medium", "high", "max" };
    private static readonly string[] ResolutionChoices = new string[] { "default", "3840x2160", "2560x1440", "1920x1080", "1664x936", "1280x720" };
    private static readonly string[] FsrQualityRawChoices = new string[] { "default", "native", "ultra quality", "quality", "balanced", "performance", "ultra performance" };

    private static string[] BuildRangeChoices(int min, int max)
    {
        string[] arr = new string[(max - min) + 2];
        arr[0] = "default";
        for (int i = min; i <= max; i++)
            arr[(i - min) + 1] = i.ToString(CultureInfo.InvariantCulture);
        return arr;
    }

    // Complete F10 options matching crates/larp-game/src/settings.rs (without NVIDIA/DLSS/Reflex)
    private static readonly F10Option[] AllF10Options = new F10Option[]
    {
        // ==================== [picture] ====================
        new F10Option("picture", "language", "Picture", "Overlay Language", new string[] { "default", "en", "de", "fr", "pl", "tr", "zh-CN", "zh-TW" }),
        new F10Option("picture", "resolution", "Picture", "Output Resolution", ResolutionChoices),
        new F10Option("picture", "frame_rate", "Picture", "Frame-rate Cap (F10)", new string[] { "default", "30", "40", "60" }),
        new F10Option("picture", "upscaler", "Picture", "Upscaler", new string[] { "default", "off", "fsr" }),
        new F10Option("picture", "upscaler_mode", "Picture", "FSR Quality Mode", FsrQualityRawChoices),
        new F10Option("picture", "upscaler_sharpening", "Picture", "Upscaler Sharpening", new string[] { "default", "off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1" }),
        new F10Option("picture", "exposure", "Picture", "Exposure (EV)", new string[] { "default", "-2.0", "-1.5", "-1.0", "-0.75", "-0.5", "-0.25", "0.0", "+0.25", "+0.5", "+0.75", "+1.0", "+1.5", "+2.0" }),
        new F10Option("picture", "borderless", "Picture", "Borderless Fullscreen (F10)", OffOn),
        new F10Option("picture", "first_person", "Picture", "First-Person View (F7)", OffOn),
        new F10Option("picture", "darner_mouse", "Picture", "Mouse & Keyboard (Darner)", OffOn),
        new F10Option("picture", "scaling_mode", "Picture", "Render Scale (Title's)", new string[] { "default", "1/1", "1/2", "2/3", "3/4", "4/5", "5/6", "7/8", "9/10", "11/12", "14/15", "29/30" }),
        new F10Option("picture", "taa", "Picture", "Temporal Anti-Aliasing (TAA)", new string[] { "default", "0", "1", "2" }),
        new F10Option("picture", "motion_blur", "Picture", "Motion Blur", OffOn),
        new F10Option("picture", "motion_blur_limit", "Picture", "Motion Blur Limit", new string[] { "default", "4", "8", "12", "16", "24", "32" }),
        new F10Option("picture", "motion_blur_scale", "Picture", "Motion Blur Scale", new string[] { "default", "0.25", "0.5", "0.75", "1", "1.5", "2" }),
        new F10Option("picture", "gamma", "Picture", "Gamma (15 = 2.4)", Gamma31),
        new F10Option("picture", "sync_interval", "Picture", "Sync Interval", new string[] { "default", "1", "2", "3", "4" }),

        // Frame Generation & Low Latency ([picture])
        new F10Option("picture", "frame_generation", "Frame Gen", "Frame Generation", new string[] { "default", "off", "2x", "3x", "4x" }),
        new F10Option("picture", "frame_generator", "Frame Gen", "Frame Generator Backend", new string[] { "default", "fsr" }),
        new F10Option("picture", "antilag2", "Frame Gen", "AMD Anti-Lag 2", OffOn),

        // Textures ([picture])
        new F10Option("picture", "texture_detail", "Textures", "Texture Detail", new string[] { "default", "full", "1 level down", "2 levels down" }),

        // ==================== [untested] ====================
        // Distance & LOD
        new F10Option("untested", "lod_scale", "Distance & LOD", "Object Detail Distance", Dist7),
        new F10Option("untested", "grass_lod", "Distance & LOD", "Grass Detail Distance", Dist7),
        new F10Option("untested", "small_cull_threshold", "Distance & LOD", "Small Object Cull Size", new string[] { "default", "0", "0.5", "1", "2", "4" }),
        new F10Option("untested", "imposter_quality", "Distance & LOD", "Imposter Quality", Qual4),
        new F10Option("untested", "vehicle_lod_bias", "Distance & LOD", "Vehicle Detail Bias", new string[] { "default", "-1", "-0.5", "0", "0.5", "1" }),
        new F10Option("untested", "vehicle_hd_count", "Distance & LOD", "High-Detail Vehicles", new string[] { "default", "0", "1", "2", "3", "4", "6", "8" }),

        // Quality
        new F10Option("untested", "vrs_enabled", "Quality", "Variable-Rate Shading (VRS)", OffOn),
        new F10Option("untested", "graphics_quality_preset", "Quality", "Graphics Quality Preset", Zero3),
        new F10Option("untested", "lighting_quality", "Quality", "Lighting Quality", Qual4),
        new F10Option("untested", "global_illumination_quality", "Quality", "Global Illumination Quality", Qual4),
        new F10Option("untested", "particle_quality", "Quality", "Particle Quality", Qual4),
        new F10Option("untested", "subsurface_scatter_quality", "Quality", "Subsurface Scattering", Qual4),
        new F10Option("untested", "tessellation", "Quality", "Tessellation", Qual4),
        new F10Option("untested", "alpha_transmission", "Quality", "Light Through Thin Surfaces", Qual4),
        new F10Option("untested", "decal_quality", "Quality", "Decal Quality", Qual4),
        new F10Option("untested", "deepsurface_quality", "Quality", "Deep Surface Quality", Qual4),
        new F10Option("untested", "fur_display_quality", "Quality", "Fur Display Quality", Qual4),
        new F10Option("untested", "hair_simulation_quality", "Quality", "Hair Simulation Quality", Qual4),
        new F10Option("untested", "hair_gpu_memory_budget", "Quality", "Hair Memory Budget", Qual4),
        new F10Option("untested", "pom_quality", "Quality", "Parallax Occlusion Quality", Qual4),
        new F10Option("untested", "tree_quality", "Quality", "Tree Quality", Qual4),
        new F10Option("untested", "tree_tessellation_enabled", "Quality", "Tree Tessellation", OffOn),
        new F10Option("untested", "damage_models_enabled", "Quality", "Damage Models", OffOn),
        new F10Option("untested", "timecycle_quality", "Quality", "Time-of-Day Quality", Qual4),
        new F10Option("untested", "lens_flares_screen_res_div_exponent", "Quality", "Lens Flare Resolution Shift", Zero4),
        new F10Option("untested", "ssro_sample_count", "Quality", "Screen-Space Samples", new string[] { "default", "1", "2", "4", "8" }),
        new F10Option("untested", "sharpen_intensity", "Quality", "Sharpening Strength (Adv.)", new string[] { "default", "0", "0.25", "0.5", "0.75", "1", "1.25", "1.5", "2" }),
        new F10Option("untested", "map_msaa", "Quality", "Map Multisampling", OffOn),
        new F10Option("untested", "async_compute_enabled", "Quality", "Asynchronous Compute", OffOn),
        new F10Option("untested", "transfer_queues_enabled", "Quality", "Transfer Queues", OffOn),
        new F10Option("untested", "desired_fps", "Quality", "Desired Frame Rate", new string[] { "default", "30", "40", "60" }),

        // Shadows & RT
        new F10Option("untested", "bvh_quality", "Shadows & RT", "Ray-Tracing Structure Quality", Qual4),
        new F10Option("untested", "rt_directional_shadows", "Shadows & RT", "Ray-Traced Sun Shadows", Qual4),
        new F10Option("untested", "rt_local_shadows", "Shadows & RT", "Ray-Traced Local Shadows", Qual4),
        new F10Option("untested", "rt_dynamic_shadows", "Shadows & RT", "Ray-Traced Moving Shadows", OffOn),
        new F10Option("untested", "rt_lod_light_shadows", "Shadows & RT", "Ray-Traced Distant Lights", OffOn),
        new F10Option("untested", "directional_shadow_quality", "Shadows & RT", "Sun Shadow Quality", Qual4),
        new F10Option("untested", "local_shadow_quality", "Shadows & RT", "Local Shadow Quality", Qual4),
        new F10Option("untested", "directional_screen_space_shadow_quality", "Shadows & RT", "Sun Screen-Space Shadows", Zero3),
        new F10Option("untested", "shadow_soft_shadows", "Shadows & RT", "Soft Shadows", Qual4),
        new F10Option("untested", "shadow_long_shadows", "Shadows & RT", "Long Shadows", OffOn),
        new F10Option("untested", "shadow_particle_shadows", "Shadows & RT", "Particle Shadows", OffOn),
        new F10Option("untested", "shadow_grass_shadows", "Shadows & RT", "Grass Shadows", Qual4),
        new F10Option("untested", "shadow_alpha_shadow_quality", "Shadows & RT", "See-Through Shadow Quality", Qual4),
        new F10Option("untested", "shadow_alpha_tinted_shadows", "Shadows & RT", "Tinted See-Through Shadows", OffOn),
        new F10Option("untested", "world_height_shadow_quality", "Shadows & RT", "Height-Map Shadow Quality", Zero3),

        // Water & Reflections
        new F10Option("untested", "reflection_quality", "Water & Reflections", "Reflection Quality", Qual4),
        new F10Option("untested", "mirror_quality", "Water & Reflections", "Mirror Quality", Qual4),
        new F10Option("untested", "water_reflection_ssr", "Water & Reflections", "Water Screen-Space Reflection", OffOn),
        new F10Option("untested", "water_reflection_res_x", "Water & Reflections", "Water Reflection Width", new string[] { "default", "256", "512", "1024", "2048" }),
        new F10Option("untested", "water_reflection_res_y", "Water & Reflections", "Water Reflection Height", new string[] { "default", "128", "256", "512", "1024" }),
        new F10Option("untested", "water_quality", "Water & Reflections", "Water Quality", Qual4),
        new F10Option("untested", "water_lighting_quality", "Water & Reflections", "Water Lighting Quality", Qual4),
        new F10Option("untested", "water_simulation_quality", "Water & Reflections", "Water Simulation Quality", Qual4),
        new F10Option("untested", "water_surface_wave_sim_quality", "Water & Reflections", "Water Wave Simulation", Qual4),
        new F10Option("untested", "water_tessellation_quality", "Water & Reflections", "Water Tessellation", Qual4),
        new F10Option("untested", "volumetrics_quality", "Water & Reflections", "Volumetrics Quality", Qual4),
        new F10Option("untested", "volumetrics_lighting_quality", "Water & Reflections", "Volumetric Lighting Quality", Qual4),
        new F10Option("untested", "volumetrics_raymarch_resolution_unclamped", "Water & Reflections", "Volumetric Full Resolution", OffOn),

        // Textures
        new F10Option("untested", "texture_quality", "Textures", "Texture Quality", Qual4),
        new F10Option("untested", "texture_streaming_quality", "Textures", "Texture Streaming Quality", Qual4),
        new F10Option("untested", "manual_mip_bias", "Textures", "Texture Level Bias", new string[] { "default", "-2", "-1", "-0.5", "0", "0.5", "1" }),
        new F10Option("untested", "decoration_resolution_shift", "Textures", "Decoration Texture Shift", Zero3),
        new F10Option("untested", "max_tex_upgrades_per_frame", "Textures", "Texture Upgrades a Frame", new string[] { "default", "1", "2", "5", "10", "20", "40" }),
        new F10Option("untested", "ped_max_texture_quality", "Textures", "People Texture Limit", Qual4),
        new F10Option("untested", "ped_prop_max_texture_quality", "Textures", "People Props Texture Limit", Qual4),
        new F10Option("untested", "vehicle_max_texture_quality", "Textures", "Vehicle Texture Limit", Qual4),
        new F10Option("untested", "weapon_max_texture_quality", "Textures", "Weapon Texture Limit", Qual4),
        new F10Option("untested", "tex_lod_scale_global", "Textures", "Texture Distance, All", Dist7),
        new F10Option("untested", "tex_lod_scale_mat_high", "Textures", "Texture Distance, High Mat.", new string[] { "default", "0.0625", "0.125", "0.1875", "0.25", "0.375", "0.5", "1" }),
        new F10Option("untested", "tex_lod_scale_mat_med", "Textures", "Texture Distance, Medium Mat.", new string[] { "default", "0.125", "0.25", "0.375", "0.5", "0.75", "1", "2" }),
        new F10Option("untested", "tex_lod_scale_mat_low", "Textures", "Texture Distance, Low Mat.", Dist7),
        new F10Option("untested", "tex_lod_scale_buildings", "Textures", "Texture Distance, Buildings", Dist7),
        new F10Option("untested", "tex_lod_scale_objects", "Textures", "Texture Distance, Objects", Dist7),
        new F10Option("untested", "tex_lod_scale_hd", "Textures", "Texture Distance, HD Models", Dist7),
        new F10Option("untested", "tex_lod_scale_orphan_hd", "Textures", "Texture Distance, Lone HD", Dist7),
        new F10Option("untested", "tex_lod_scale_lod", "Textures", "Texture Distance, Distant", new string[] { "default", "0.5", "1", "1.5", "2", "3", "4", "8" }),
        new F10Option("untested", "tex_lod_scale_slod1", "Textures", "Texture Distance, Far 1", new string[] { "default", "1", "2", "3", "4", "6", "8", "16" }),
        new F10Option("untested", "tex_lod_scale_slod2", "Textures", "Texture Distance, Far 2", new string[] { "default", "2", "4", "6", "8", "12", "16", "32" }),
        new F10Option("untested", "tex_lod_scale_slod3", "Textures", "Texture Distance, Far 3", new string[] { "default", "4", "8", "12", "16", "24", "32", "64" }),
        new F10Option("untested", "tex_lod_scale_slod4", "Textures", "Texture Distance, Far 4", new string[] { "default", "8", "16", "24", "32", "48", "64", "128" })
    };

    public SanLauncherWindow()
    {
        baseDir = AppDomain.CurrentDomain.BaseDirectory;
        cfgPath = System.IO.Path.Combine(baseDir, "launcher.cfg");
        settingsIniPath = System.IO.Path.Combine(baseDir, "data", "7952987A", "settings.ini");

        DetectGpuHardware();
        LoadLauncherConfig();
        AutoValidateOrLocateGameExe();
        LoadSettingsIni();
        ApplySilentDefaultsIfUnset();
        LoadControlsIni();

        Title = "San AMD-Enhanced Launcher";
        LoadEmbeddedWindowIcon();
        Width = 990;
        Height = 670;
        MinWidth = 910;
        MinHeight = 590;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        ApplyThemeResources();
        InstallGlobalControlStyles();
        SetResourceReference(BackgroundProperty, "BgApp");
        SetResourceReference(ForegroundProperty, "FgPrimary");
        SourceInitialized += delegate { ApplyTitleBarTheme(); };
        Activated += delegate { ReloadSettingsIniIfChanged(); };
        Closing += delegate { StopWarmupIfRunning(); };

        Grid root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        root.Children.Add(BuildSidebar());

        pageHost = new ContentControl { Margin = new Thickness(26, 22, 26, 22) };
        Grid.SetColumn(pageHost, 1);
        root.Children.Add(pageHost);

        Content = root;

        pages["Play"] = BuildPlayPage();
        pages["Setup"] = BuildSetupPage();
        pages["Saves"] = BuildSavesPage();
        pages["Settings"] = BuildSettingsPage();

        SwitchTab("Play");
        TriggerCacheSizeScan();
    }

    private void LoadEmbeddedWindowIcon()
    {
        try
        {
            string exePath = typeof(SanLauncherWindow).Assembly.Location;
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                exePath = Process.GetCurrentProcess().MainModule.FileName;
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                return;

            // ExtractAssociatedIcon owns its HICON handle and frees it via Dispose().
            using (System.Drawing.Icon appIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
            {
                if (appIcon == null || appIcon.Handle == IntPtr.Zero) return;
                System.Windows.Media.Imaging.BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                    appIcon.Handle,
                    Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                Icon = src;
            }
        }
        catch { }
    }

    // ==================== GPU & FSR VERSION DETECTION ====================
    private void DetectGpuHardware()
    {
        try
        {
            using (RegistryKey root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            {
                if (root == null) return;
                string fallbackName = "DirectX 12 GPU";
                int fallbackVen = 0, fallbackDev = 0;

                foreach (string sub in root.GetSubKeyNames())
                {
                    if (sub.Length != 4) continue;
                    using (RegistryKey k = root.OpenSubKey(sub))
                    {
                        if (k == null) continue;
                        string name = k.GetValue("DriverDesc") as string;
                        if (string.IsNullOrEmpty(name)) continue;

                        int ven = 0, dev = 0;
                        string matchId = k.GetValue("MatchingDeviceId") as string;
                        if (!string.IsNullOrEmpty(matchId))
                            ParsePciIds(matchId, out ven, out dev);
                        if (ven == 0)
                        {
                            string[] hwIds = k.GetValue("HardwareInformation.BiosString") as string[];
                            if (hwIds == null)
                            {
                                string infSec = k.GetValue("InfSection") as string;
                                if (!string.IsNullOrEmpty(infSec) && infSec.IndexOf("AMDGPU", StringComparison.OrdinalIgnoreCase) >= 0)
                                    ven = 0x1002;
                            }
                        }

                        if (name.IndexOf("RX ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            detectedGpuName = name;
                            detectedVendorId = ven;
                            detectedDeviceId = dev;
                            return;
                        }
                        if (name.IndexOf("Basic", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            fallbackName = name;
                            fallbackVen = ven;
                            fallbackDev = dev;
                        }
                    }
                }
                detectedGpuName = fallbackName;
                detectedVendorId = fallbackVen;
                detectedDeviceId = fallbackDev;
            }
        }
        catch { }
    }

    private static void ParsePciIds(string idStr, out int ven, out int dev)
    {
        ven = 0;
        dev = 0;
        try
        {
            Match mv = Regex.Match(idStr, @"VEN_([0-9A-Fa-f]{4})");
            Match md = Regex.Match(idStr, @"DEV_([0-9A-Fa-f]{4})");
            if (mv.Success) int.TryParse(mv.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ven);
            if (md.Success) int.TryParse(md.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out dev);
        }
        catch { }
    }

    private bool IsRdna4Gpu()
    {
        if (detectedDeviceId >= 0x7500 && detectedDeviceId <= 0x75FF && (detectedVendorId == 0x1002 || detectedVendorId == 0))
            return true;
        if (!string.IsNullOrEmpty(detectedGpuName) &&
            (detectedGpuName.IndexOf("RX 90", StringComparison.OrdinalIgnoreCase) >= 0 ||
             detectedGpuName.IndexOf("9070", StringComparison.OrdinalIgnoreCase) >= 0 ||
             detectedGpuName.IndexOf("9060", StringComparison.OrdinalIgnoreCase) >= 0))
            return true;
        return false;
    }

    private string GetDetectedFsrLabel(out bool dllsReady, out string detail)
    {
        string fsrDir = System.IO.Path.Combine(baseDir, "bin", "fsr");
        string loaderDll = System.IO.Path.Combine(fsrDir, "amd_fidelityfx_loader_dx12.dll");
        string upscalerDll = System.IO.Path.Combine(fsrDir, "amd_fidelityfx_upscaler_dx12.dll");
        if (!File.Exists(loaderDll) || !File.Exists(upscalerDll))
        {
            dllsReady = false;
            detail = "bin\\fsr DLLs missing";
            return "FSR (Missing DLL)";
        }

        dllsReady = true;
        int major = 3;
        string dllVerStr = "";
        try
        {
            FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(upscalerDll);
            major = fvi.FileMajorPart;
            dllVerStr = fvi.FileMajorPart + "." + fvi.FileMinorPart + "." + fvi.FileBuildPart;
        }
        catch { }

        if (major >= 4 && IsRdna4Gpu())
        {
            detail = "Upscaler DLL " + (string.IsNullOrEmpty(dllVerStr) ? "4.x" : dllVerStr) + " (RDNA 4)";
            return "AMD FSR 4";
        }
        detail = "Upscaler DLL " + (string.IsNullOrEmpty(dllVerStr) ? "3.1" : dllVerStr) + " (FSR 3.1 fallback)";
        return "AMD FSR 3.1";
    }

    // ==================== DYNAMIC INTERNAL RENDER RESOLUTION ====================
    private void GetEffectiveOutputResolution(out int outW, out int outH)
    {
        string rawRes = GetF10Value("resolution");
        if (!string.IsNullOrEmpty(rawRes) && !string.Equals(rawRes, "default", StringComparison.OrdinalIgnoreCase))
        {
            int xIdx = rawRes.IndexOf('x');
            if (xIdx > 0)
            {
                int pw, ph;
                if (int.TryParse(rawRes.Substring(0, xIdx), out pw) &&
                    int.TryParse(rawRes.Substring(xIdx + 1), out ph) &&
                    pw > 0 && ph > 0)
                {
                    outW = pw;
                    outH = ph;
                    return;
                }
            }
        }
        try
        {
            System.Drawing.Rectangle bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            if (bounds.Width >= 640 && bounds.Height >= 480)
            {
                outW = bounds.Width;
                outH = bounds.Height;
                return;
            }
        }
        catch { }
        outW = 3840;
        outH = 2160;
    }

    private static double GetFsrScaleDivisor(string rawMode)
    {
        if (string.Equals(rawMode, "native", StringComparison.OrdinalIgnoreCase)) return 1.0;
        if (string.Equals(rawMode, "ultra quality", StringComparison.OrdinalIgnoreCase)) return 1.3;
        if (string.Equals(rawMode, "quality", StringComparison.OrdinalIgnoreCase)) return 1.5;
        if (string.Equals(rawMode, "balanced", StringComparison.OrdinalIgnoreCase)) return 1.7;
        if (string.Equals(rawMode, "performance", StringComparison.OrdinalIgnoreCase)) return 2.0;
        if (string.Equals(rawMode, "ultra performance", StringComparison.OrdinalIgnoreCase)) return 3.0;
        return 0.0;
    }

    private string FormatFsrChoiceLabel(string rawMode, int outW, int outH)
    {
        if (string.Equals(rawMode, "default", StringComparison.OrdinalIgnoreCase))
            return "Default (Auto)";
        double div = GetFsrScaleDivisor(rawMode);
        if (div <= 0.0) return rawMode;

        int rw = (int)Math.Round(outW / div);
        int rh = (int)Math.Round(outH / div);
        if (div > 1.0 && (rh & 1) == 1) rh -= 1;

        string niceName = rawMode;
        if (string.Equals(rawMode, "native", StringComparison.OrdinalIgnoreCase)) niceName = "Native AA";
        else if (string.Equals(rawMode, "ultra quality", StringComparison.OrdinalIgnoreCase)) niceName = "Ultra Quality";
        else if (string.Equals(rawMode, "quality", StringComparison.OrdinalIgnoreCase)) niceName = "Quality";
        else if (string.Equals(rawMode, "balanced", StringComparison.OrdinalIgnoreCase)) niceName = "Balanced";
        else if (string.Equals(rawMode, "performance", StringComparison.OrdinalIgnoreCase)) niceName = "Performance";
        else if (string.Equals(rawMode, "ultra performance", StringComparison.OrdinalIgnoreCase)) niceName = "Ultra Performance";

        return niceName + " (" + rw + "x" + rh + ")";
    }

    private ComboChoice[] BuildFsrQualityChoices()
    {
        int outW, outH;
        GetEffectiveOutputResolution(out outW, out outH);
        ComboChoice[] arr = new ComboChoice[FsrQualityRawChoices.Length];
        for (int i = 0; i < FsrQualityRawChoices.Length; i++)
        {
            string raw = FsrQualityRawChoices[i];
            arr[i] = new ComboChoice(raw, FormatFsrChoiceLabel(raw, outW, outH));
        }
        return arr;
    }

    private void RefreshDynamicFsrCombos()
    {
        ComboChoice[] updated = BuildFsrQualityChoices();
        string curVal = GetF10Value("upscaler_mode");
        PopulateComboChoices(cmbQuickFsr, updated, curVal);
        ComboBox settingsFsrCb;
        if (f10Combos.TryGetValue("upscaler_mode", out settingsFsrCb))
            PopulateComboChoices(settingsFsrCb, updated, curVal);
    }

    private static void PopulateComboChoices(ComboBox cb, object[] choices, string selectedRaw)
    {
        if (cb == null) return;
        cb.Items.Clear();
        for (int i = 0; i < choices.Length; i++)
            cb.Items.Add(choices[i]);
        SelectComboValue(cb, selectedRaw);
    }

    // ==================== THEME ENGINE (DARK + LIGHT) ====================
    private void ApplyThemeResources()
    {
        if (darkMode)
        {
            SetRes("BgApp", "#0D1117");
            SetRes("BgSidebar", "#131924");
            SetRes("BgCard", "#1A2232");
            SetRes("BgInput", "#101622");
            SetRes("BgHover", "#242F44");
            SetRes("BgPressed", "#2D3A52");
            SetRes("BorderSub", "#29354D");
            SetRes("BorderStrong", "#3B4B6B");
            SetRes("FgPrimary", "#F1F5F9");
            SetRes("FgMuted", "#94A3B8");
            SetRes("Accent", "#E11D48");
            SetRes("AccentHov", "#F43F5E");
            SetRes("AccentFg", "#FFFFFF");
            SetRes("SwitchTrackOff", "#1E293B");
            SetRes("SwitchTrackBorderOff", "#3B4B6B");
            SetRes("SwitchKnob", "#E2E8F0");
            SetRes("ScrollTrack", "#101622");
            SetRes("ScrollThumb", "#334155");
            SetRes("ScrollThumbHover", "#475569");
            SetRes("OkGreen", "#22C55E");
            SetRes("WarnAmber", "#F59E0B");
            SetRes("ErrRed", "#EF4444");
        }
        else
        {
            SetRes("BgApp", "#F3F6FA");
            SetRes("BgSidebar", "#FFFFFF");
            SetRes("BgCard", "#FFFFFF");
            SetRes("BgInput", "#EEF2F7");
            SetRes("BgHover", "#E2E8F0");
            SetRes("BgPressed", "#CBD5E1");
            SetRes("BorderSub", "#D5DEE9");
            SetRes("BorderStrong", "#94A3B8");
            SetRes("FgPrimary", "#0F172A");
            SetRes("FgMuted", "#475569");
            SetRes("Accent", "#E11D48");
            SetRes("AccentHov", "#BE123C");
            SetRes("AccentFg", "#FFFFFF");
            SetRes("SwitchTrackOff", "#CBD5E1");
            SetRes("SwitchTrackBorderOff", "#94A3B8");
            SetRes("SwitchKnob", "#FFFFFF");
            SetRes("ScrollTrack", "#E2E8F0");
            SetRes("ScrollThumb", "#94A3B8");
            SetRes("ScrollThumbHover", "#64748B");
            SetRes("OkGreen", "#16A34A");
            SetRes("WarnAmber", "#D97706");
            SetRes("ErrRed", "#DC2626");
        }

        ApplyTitleBarTheme();
        if (btnThemeToggle != null)
            btnThemeToggle.Content = darkMode ? "Switch to Light Mode" : "Switch to Dark Mode";
    }

    private void SetRes(string key, string hex)
    {
        SolidColorBrush b = (SolidColorBrush)(new BrushConverter().ConvertFrom(hex));
        b.Freeze();
        Resources[key] = b;
        if (Application.Current != null)
            Application.Current.Resources[key] = b;
    }

    private static object DynRes(string key)
    {
        return new DynamicResourceExtension(key);
    }

    private void InstallGlobalControlStyles()
    {
        try
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'" +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'" +
                "       TargetType='{x:Type ScrollBar}'>" +
                "  <Setter Property='Stylus.IsFlicksEnabled' Value='false'/>" +
                "  <Setter Property='Background' Value='{DynamicResource ScrollTrack}'/>" +
                "  <Setter Property='Width' Value='10'/>" +
                "  <Setter Property='MinWidth' Value='10'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='{x:Type ScrollBar}'>" +
                "        <Grid Background='{TemplateBinding Background}' SnapsToDevicePixels='true'>" +
                "          <Track Name='PART_Track' IsDirectionReversed='true'>" +
                "            <Track.DecreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='false'/>" +
                "            </Track.DecreaseRepeatButton>" +
                "            <Track.Thumb>" +
                "              <Thumb>" +
                "                <Thumb.Template>" +
                "                  <ControlTemplate TargetType='{x:Type Thumb}'>" +
                "                    <Border x:Name='Bd' CornerRadius='4' Margin='2' Background='{DynamicResource ScrollThumb}'/>" +
                "                    <ControlTemplate.Triggers>" +
                "                      <Trigger Property='IsMouseOver' Value='true'>" +
                "                        <Setter TargetName='Bd' Property='Background' Value='{DynamicResource ScrollThumbHover}'/>" +
                "                      </Trigger>" +
                "                    </ControlTemplate.Triggers>" +
                "                  </ControlTemplate>" +
                "                </Thumb.Template>" +
                "              </Thumb>" +
                "            </Track.Thumb>" +
                "            <Track.IncreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='false'/>" +
                "            </Track.IncreaseRepeatButton>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "  <Style.Triggers>" +
                "    <Trigger Property='Orientation' Value='Horizontal'>" +
                "      <Setter Property='Width' Value='Auto'/>" +
                "      <Setter Property='MinWidth' Value='0'/>" +
                "      <Setter Property='Height' Value='10'/>" +
                "      <Setter Property='MinHeight' Value='10'/>" +
                "      <Setter Property='Template'>" +
                "        <Setter.Value>" +
                "          <ControlTemplate TargetType='{x:Type ScrollBar}'>" +
                "            <Grid Background='{TemplateBinding Background}' SnapsToDevicePixels='true'>" +
                "              <Track Name='PART_Track' IsDirectionReversed='false'>" +
                "                <Track.DecreaseRepeatButton>" +
                "                  <RepeatButton Command='ScrollBar.PageLeftCommand' Opacity='0' Focusable='false'/>" +
                "                </Track.DecreaseRepeatButton>" +
                "                <Track.Thumb>" +
                "                  <Thumb>" +
                "                    <Thumb.Template>" +
                "                      <ControlTemplate TargetType='{x:Type Thumb}'>" +
                "                        <Border x:Name='Bd' CornerRadius='4' Margin='2' Background='{DynamicResource ScrollThumb}'/>" +
                "                        <ControlTemplate.Triggers>" +
                "                          <Trigger Property='IsMouseOver' Value='true'>" +
                "                            <Setter TargetName='Bd' Property='Background' Value='{DynamicResource ScrollThumbHover}'/>" +
                "                          </Trigger>" +
                "                        </ControlTemplate.Triggers>" +
                "                      </ControlTemplate>" +
                "                    </Thumb.Template>" +
                "                  </Thumb>" +
                "                </Track.Thumb>" +
                "                <Track.IncreaseRepeatButton>" +
                "                  <RepeatButton Command='ScrollBar.PageRightCommand' Opacity='0' Focusable='false'/>" +
                "                </Track.IncreaseRepeatButton>" +
                "              </Track>" +
                "            </Grid>" +
                "          </ControlTemplate>" +
                "        </Setter.Value>" +
                "      </Setter>" +
                "    </Trigger>" +
                "  </Style.Triggers>" +
                "</Style>";
            Style sbStyle = (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            Resources[typeof(ScrollBar)] = sbStyle;
            if (Application.Current != null)
                Application.Current.Resources[typeof(ScrollBar)] = sbStyle;
        }
        catch { }
    }

    private void ApplyTitleBarTheme()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int val = darkMode ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, 20, ref val, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref val, sizeof(int));
        }
        catch { }
    }

    // ==================== SIDEBAR ====================
    private UIElement BuildSidebar()
    {
        Border side = new Border { BorderThickness = new Thickness(0, 0, 1, 0) };
        side.SetResourceReference(Border.BackgroundProperty, "BgSidebar");
        side.SetResourceReference(Border.BorderBrushProperty, "BorderSub");
        Grid.SetColumn(side, 0);

        DockPanel dock = new DockPanel { Margin = new Thickness(14, 22, 14, 16) };

        StackPanel brand = new StackPanel { Margin = new Thickness(8, 0, 0, 24) };
        TextBlock bTitle = new TextBlock { Text = "SAN", FontSize = 22, FontWeight = FontWeights.Bold };
        bTitle.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        TextBlock bSub = new TextBlock { Text = "AMD-ENHANCED", FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 0) };
        bSub.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        brand.Children.Add(bTitle);
        brand.Children.Add(bSub);
        DockPanel.SetDock(brand, Dock.Top);
        dock.Children.Add(brand);

        StackPanel bottom = new StackPanel();
        btnThemeToggle = MakeButton(darkMode ? "Switch to Light Mode" : "Switch to Dark Mode", "BgInput", "FgPrimary", 0, 34, 12, false);
        btnThemeToggle.Margin = new Thickness(0, 0, 0, 10);
        btnThemeToggle.Click += delegate
        {
            darkMode = !darkMode;
            ApplyThemeResources();
            SaveLauncherConfig();
            RefreshAll();
        };
        bottom.Children.Add(btnThemeToggle);

        Border statusCard = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8) };
        statusCard.SetResourceReference(Border.BackgroundProperty, "BgInput");
        statusCard.SetResourceReference(Border.BorderBrushProperty, "BorderSub");
        StackPanel stRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        dotSidebarStatus = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        lblSidebarStatus = new TextBlock { Text = "Checking...", FontSize = 12 };
        lblSidebarStatus.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        stRow.Children.Add(dotSidebarStatus);
        stRow.Children.Add(lblSidebarStatus);
        statusCard.Child = stRow;
        bottom.Children.Add(statusCard);

        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);

        StackPanel nav = new StackPanel();
        string[] tabs = new string[] { "Play", "Setup", "Saves", "Settings" };
        for (int i = 0; i < tabs.Length; i++)
        {
            string tabName = tabs[i];
            Border item = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(3, 0, 0, 0),
                BorderBrush = Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(12, 11, 14, 11),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            TextBlock tb = new TextBlock { Text = tabName, FontSize = 14, FontWeight = FontWeights.SemiBold };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
            item.Child = tb;
            item.MouseLeftButtonUp += delegate { SwitchTab(tabName); };
            item.MouseEnter += delegate { if (item.Tag == null) item.SetResourceReference(Border.BackgroundProperty, "BgHover"); };
            item.MouseLeave += delegate { if (item.Tag == null) item.Background = Brushes.Transparent; };
            navItems[tabName] = item;
            nav.Children.Add(item);
        }
        dock.Children.Add(nav);

        side.Child = dock;
        return side;
    }

    private void SwitchTab(string name)
    {
        activeTab = name;
        foreach (KeyValuePair<string, Border> kv in navItems)
        {
            bool active = (kv.Key == name);
            kv.Value.Tag = active ? "active" : null;
            if (active)
            {
                kv.Value.SetResourceReference(Border.BackgroundProperty, "BgCard");
                kv.Value.SetResourceReference(Border.BorderBrushProperty, "Accent");
            }
            else
            {
                kv.Value.Background = Brushes.Transparent;
                kv.Value.BorderBrush = Brushes.Transparent;
            }
        }
        ReloadSettingsIniIfChanged();
        pageHost.Content = pages[name];
        if (name == "Settings")
            ShowSettingsCategory(activeSettingsGroup);
        RefreshAll();
    }

    // ==================== TAB 1: PLAY ====================
    private UIElement BuildPlayPage()
    {
        ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        StackPanel sp = new StackPanel();
        sp.Children.Add(MakeTitle("Play", "Quick-tune console mode, ray tracing, resolution, FSR quality, and FPS cap."));

        // Quick Launch Tuning Card
        StackPanel qStack = new StackPanel();

        // Top row: Detected GPU + Active FSR Version Badge
        Grid gpuRow = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        gpuRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gpuRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        StackPanel gpuInfo = new StackPanel();
        gpuInfo.Children.Add(MakeSectionLabel("DETECTED GPU"));
        TextBlock gpuText = new TextBlock { Text = detectedGpuName, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) };
        gpuText.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        gpuInfo.Children.Add(gpuText);
        gpuRow.Children.Add(gpuInfo);

        pillPlayFsrBadge = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 5, 12, 5),
            VerticalAlignment = VerticalAlignment.Center
        };
        pillPlayFsrBadge.SetResourceReference(Border.BackgroundProperty, "BgInput");
        pillPlayFsrBadge.SetResourceReference(Border.BorderBrushProperty, "BorderSub");
        lblPlayFsrBadge = new TextBlock { FontSize = 12, FontWeight = FontWeights.Bold };
        pillPlayFsrBadge.Child = lblPlayFsrBadge;
        Grid.SetColumn(pillPlayFsrBadge, 1);
        gpuRow.Children.Add(pillPlayFsrBadge);

        qStack.Children.Add(gpuRow);

        // Quick Controls Row 1: Console Mode | Ray Tracing | FPS Cap
        Grid row1 = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });

        // Console Mode
        StackPanel colConsole = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        colConsole.Children.Add(MakeSectionLabel("CONSOLE MODE"));
        StackPanel cRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        string[] cVals = new string[] { "series-x", "series-s" };
        string[] cLabs = new string[] { "Series X", "Series S" };
        for (int i = 0; i < cVals.Length; i++)
        {
            string cv = cVals[i];
            Button cb = MakeButton(cLabs[i], "BgInput", "FgPrimary", 0, 32, 12, true);
            cb.Padding = new Thickness(13, 0, 13, 0);
            cb.Margin = new Thickness(0, 0, 6, 0);
            cb.Tag = cv;
            cb.Click += delegate { consoleMode = cv; SaveLauncherConfig(); RefreshAll(); };
            playConsoleBtns.Add(cb);
            cRow.Children.Add(cb);
        }
        colConsole.Children.Add(cRow);
        row1.Children.Add(colConsole);

        // Ray Tracing ON / OFF
        StackPanel colRt = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        colRt.Children.Add(MakeSectionLabel("RAY TRACING"));
        StackPanel rtRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        bool[] rtVals = new bool[] { true, false };
        string[] rtLabs = new string[] { "RT ON", "RT OFF" };
        for (int i = 0; i < rtVals.Length; i++)
        {
            bool rv = rtVals[i];
            Button rb = MakeButton(rtLabs[i], "BgInput", "FgPrimary", 0, 32, 12, true);
            rb.Padding = new Thickness(14, 0, 14, 0);
            rb.Margin = new Thickness(0, 0, 6, 0);
            rb.Tag = rv ? "1" : "0";
            rb.Click += delegate { hwRt = rv; SaveLauncherConfig(); RefreshAll(); };
            playRtBtns.Add(rb);
            rtRow.Children.Add(rb);
        }
        colRt.Children.Add(rtRow);
        Grid.SetColumn(colRt, 1);
        row1.Children.Add(colRt);

        // FPS Cap
        StackPanel colFps = new StackPanel();
        colFps.Children.Add(MakeSectionLabel("FPS CAP"));
        cmbQuickFps = MakeCombo(FpsChoices);
        cmbQuickFps.Margin = new Thickness(0, 6, 0, 0);
        cmbQuickFps.SelectionChanged += delegate
        {
            if (suppressSync || cmbQuickFps.SelectedItem == null) return;
            fpsCap = GetComboRawValue(cmbQuickFps);
            SaveLauncherConfig();
            RefreshAll();
        };
        colFps.Children.Add(cmbQuickFps);
        Grid.SetColumn(colFps, 2);
        row1.Children.Add(colFps);

        qStack.Children.Add(row1);

        // Quick Controls Row 2: Output Resolution | FSR Quality (with dynamic internal resolution)
        Grid row2 = new Grid();
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });

        StackPanel colRes = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        colRes.Children.Add(MakeSectionLabel("OUTPUT RESOLUTION"));
        cmbQuickRes = MakeCombo(ResolutionChoices);
        cmbQuickRes.Margin = new Thickness(0, 6, 0, 0);
        cmbQuickRes.SelectionChanged += delegate
        {
            if (suppressSync || cmbQuickRes.SelectedItem == null) return;
            SetF10Value("resolution", GetComboRawValue(cmbQuickRes));
        };
        colRes.Children.Add(cmbQuickRes);
        row2.Children.Add(colRes);

        StackPanel colFsr = new StackPanel();
        colFsr.Children.Add(MakeSectionLabel("FSR QUALITY (INTERNAL RENDER RESOLUTION)"));
        cmbQuickFsr = MakeCombo(BuildFsrQualityChoices());
        cmbQuickFsr.Margin = new Thickness(0, 6, 0, 0);
        cmbQuickFsr.SelectionChanged += delegate
        {
            if (suppressSync || cmbQuickFsr.SelectedItem == null) return;
            string picked = GetComboRawValue(cmbQuickFsr);
            if (!string.Equals(picked, "default", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(GetF10Value("upscaler"), "off", StringComparison.OrdinalIgnoreCase))
                f10Values["upscaler"] = "fsr";
            SetF10Value("upscaler_mode", picked);
        };
        colFsr.Children.Add(cmbQuickFsr);
        Grid.SetColumn(colFsr, 1);
        row2.Children.Add(colFsr);

        qStack.Children.Add(row2);
        sp.Children.Add(MakeCard(qStack));

        // Active Profile Summary Card
        StackPanel sumStack = new StackPanel();
        sumStack.Children.Add(MakeSectionLabel("ACTIVE PROFILE SUMMARY"));
        lblPlaySummary = new TextBlock { FontSize = 13, Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap };
        lblPlaySummary.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        sumStack.Children.Add(lblPlaySummary);

        Grid stats = new Grid();
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        StackPanel stL = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        stL.Children.Add(MakeSectionLabel("GAME DIRECTORY"));
        lblPlayGameStatus = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        stL.Children.Add(lblPlayGameStatus);

        StackPanel stR = new StackPanel();
        stR.Children.Add(MakeSectionLabel("SHADER & PIPELINE CACHE"));
        lblPlayCache = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0) };
        lblPlayCache.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        stR.Children.Add(lblPlayCache);
        Grid.SetColumn(stR, 1);

        stats.Children.Add(stL);
        stats.Children.Add(stR);
        sumStack.Children.Add(stats);
        sp.Children.Add(MakeCard(sumStack));

        // Primary Action Row
        WrapPanel actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        Button btnPlay = MakeButton("PLAY GAME", "Accent", "AccentFg", 185, 46, 15, true);
        btnPlay.Margin = new Thickness(0, 0, 10, 8);
        btnPlay.Click += delegate { LaunchGame(); };
        actions.Children.Add(btnPlay);

        btnPlayWarmup = MakeButton("Warm Up Shaders & Pipelines", "BgCard", "FgPrimary", 205, 46, 12.5, true);
        btnPlayWarmup.Margin = new Thickness(0, 0, 10, 8);
        btnPlayWarmup.Click += delegate { ToggleShaderWarmup(); };
        actions.Children.Add(btnPlayWarmup);

        Button btnPreset = MakeButton("RDNA 4 Preset", "BgCard", "FgPrimary", 130, 46, 12.5, true);
        btnPreset.Margin = new Thickness(0, 0, 10, 8);
        btnPreset.Click += delegate { ApplyRdna4Preset(); };
        actions.Children.Add(btnPreset);

        Button btnLog = MakeButton("Crash Log", "BgCard", "FgPrimary", 100, 46, 12.5, false);
        btnLog.Margin = new Thickness(0, 0, 0, 8);
        btnLog.Click += delegate { OpenCrashLog(); };
        actions.Children.Add(btnLog);

        sp.Children.Add(actions);

        // Live Warmup Progress Panel on Play Tab (shown when warmup is active or finished)
        StackPanel playWarmInner = new StackPanel();
        Grid pwHeader = new Grid();
        pwHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pwHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        lblPlayWarmupStatus = new TextBlock { Text = "Idle", FontSize = 12.5, FontWeight = FontWeights.SemiBold };
        lblPlayWarmupStatus.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        pwHeader.Children.Add(lblPlayWarmupStatus);
        lblPlayWarmupEta = new TextBlock { Text = "", FontSize = 12, FontWeight = FontWeights.SemiBold };
        lblPlayWarmupEta.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        Grid.SetColumn(lblPlayWarmupEta, 1);
        pwHeader.Children.Add(lblPlayWarmupEta);
        playWarmInner.Children.Add(pwHeader);

        pbPlayWarmup = MakeProgressBar(8);
        pbPlayWarmup.Margin = new Thickness(0, 8, 0, 0);
        playWarmInner.Children.Add(pbPlayWarmup);
        playWarmInner.Children.Add(MakeWarmupHelperNote());
        cardPlayWarmup = MakeCard(playWarmInner);
        cardPlayWarmup.Margin = new Thickness(0, 4, 0, 8);
        cardPlayWarmup.Visibility = Visibility.Collapsed;
        sp.Children.Add(cardPlayWarmup);

        lblPlayFeedback = new TextBlock { Text = "All F10 graphics settings sync two-way with data\\7952987A\\settings.ini.", FontSize = 12, Margin = new Thickness(2, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        lblPlayFeedback.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        sp.Children.Add(lblPlayFeedback);

        sv.Content = sp;
        return sv;
    }

    // ==================== TAB 2: SETUP ====================
    private UIElement BuildSetupPage()
    {
        ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        StackPanel sp = new StackPanel();
        sp.Children.Add(MakeTitle("Setup", "Select your unpacked game directory, verify/download runtime DLLs, and warm up caches."));

        StackPanel dirStack = new StackPanel();
        dirStack.Children.Add(MakeSectionLabel("GAME DIRECTORY (FOLDER CONTAINING game_scarlett_master.exe)"));

        Grid row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });

        txtGameDir = new TextBox
        {
            Text = gameDir,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        txtGameDir.SetResourceReference(TextBox.BackgroundProperty, "BgInput");
        txtGameDir.SetResourceReference(TextBox.ForegroundProperty, "FgPrimary");
        txtGameDir.SetResourceReference(TextBox.CaretBrushProperty, "FgPrimary");
        txtGameDir.SetResourceReference(TextBox.BorderBrushProperty, "BorderSub");
        txtGameDir.LostFocus += delegate { if (!suppressSync) SetGameDirectory(txtGameDir.Text.Trim(), false); };
        txtGameDir.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SetGameDirectory(txtGameDir.Text.Trim(), true);
                e.Handled = true;
            }
        };
        row.Children.Add(txtGameDir);

        Button btnPickDir = MakeButton("Select Folder...", "Accent", "AccentFg", 120, 34, 12.5, true);
        btnPickDir.Margin = new Thickness(10, 0, 0, 0);
        btnPickDir.Click += delegate { BrowseGameDirectory(); };
        Grid.SetColumn(btnPickDir, 1);
        row.Children.Add(btnPickDir);
        dirStack.Children.Add(row);

        lblResolvedExe = new TextBlock { FontSize = 12, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        dirStack.Children.Add(lblResolvedExe);
        sp.Children.Add(MakeCard(dirStack));

        // Dependency health + Auto-Download Missing DLLs card
        StackPanel depStack = new StackPanel();
        depStack.Children.Add(MakeSectionLabel("RUNTIME DLL & SHADER HEALTH CHECK"));
        pnlChecks = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        depStack.Children.Add(pnlChecks);

        StackPanel dlRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        btnDownloadDlls = MakeButton("Auto-Download Missing DLLs", "Accent", "AccentFg", 205, 34, 12.5, true);
        btnDownloadDlls.Click += delegate { StartMissingDllDownload(); };
        dlRow.Children.Add(btnDownloadDlls);

        lblDllDownloadStatus = new TextBlock { Text = "Checks bin\\D3D12, bin\\SDL3.dll, and bin\\fsr from official releases.", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        lblDllDownloadStatus.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        dlRow.Children.Add(lblDllDownloadStatus);
        depStack.Children.Add(dlRow);

        pbDllDownload = MakeProgressBar(7);
        pbDllDownload.Margin = new Thickness(0, 8, 0, 0);
        pbDllDownload.Visibility = Visibility.Collapsed;
        depStack.Children.Add(pbDllDownload);

        sp.Children.Add(MakeCard(depStack));

        // Warmup & Cache Maintenance Card
        StackPanel warmStack = new StackPanel();
        warmStack.Children.Add(MakeSectionLabel("SHADER & PIPELINE WARMUP / MAINTENANCE"));

        Grid thGrid = new Grid { Margin = new Thickness(0, 8, 0, 10) };
        thGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        thGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(195) });
        TextBlock thLab = new TextBlock { Text = "Shader Compile Threads (LARP_PRELOAD_THREADS)", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        thLab.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        thGrid.Children.Add(thLab);
        cmbSetupThreads = MakeCombo(PreloadThreadChoices);
        SelectComboValue(cmbSetupThreads, preloadThreads);
        cmbSetupThreads.SelectionChanged += delegate
        {
            if (suppressSync || cmbSetupThreads.SelectedItem == null) return;
            preloadThreads = GetComboRawValue(cmbSetupThreads);
            SaveLauncherConfig();
            RefreshAll();
        };
        Grid.SetColumn(cmbSetupThreads, 1);
        thGrid.Children.Add(cmbSetupThreads);
        warmStack.Children.Add(thGrid);

        WrapPanel maint = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        btnSetupWarmup = MakeButton("Warm Up Shaders & Pipelines", "Accent", "AccentFg", 205, 34, 12.5, true);
        btnSetupWarmup.Margin = new Thickness(0, 0, 10, 6);
        btnSetupWarmup.Click += delegate { ToggleShaderWarmup(); };
        maint.Children.Add(btnSetupWarmup);

        Button btnRe = MakeButton("Re-check", "BgInput", "FgPrimary", 95, 34, 12.5, false);
        btnRe.Margin = new Thickness(0, 0, 10, 6);
        btnRe.Click += delegate { DetectGpuHardware(); AutoValidateOrLocateGameExe(); TriggerCacheSizeScan(); RefreshAll(); SetStatusText(lblSetupFeedback, "Runtime health check updated.", "FgMuted"); };
        maint.Children.Add(btnRe);

        Button btnClear = MakeButton("Clear Shader Cache", "BgInput", "FgPrimary", 140, 34, 12.5, false);
        btnClear.Margin = new Thickness(0, 0, 10, 6);
        btnClear.Click += delegate { ClearCache(); };
        maint.Children.Add(btnClear);

        Button btnOpen = MakeButton("Open Install Folder", "BgInput", "FgPrimary", 140, 34, 12.5, false);
        btnOpen.Margin = new Thickness(0, 0, 10, 6);
        btnOpen.Click += delegate { SafeOpenPath("explorer.exe", baseDir); };
        maint.Children.Add(btnOpen);

        lblSetupCacheSize = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 6) };
        lblSetupCacheSize.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        maint.Children.Add(lblSetupCacheSize);
        warmStack.Children.Add(maint);

        // Warmup progress bar & ETA on Setup tab
        Grid swHeader = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        swHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        swHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        lblSetupWarmupStatus = new TextBlock { Text = "Warmup idle", FontSize = 12, FontWeight = FontWeights.SemiBold };
        lblSetupWarmupStatus.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        swHeader.Children.Add(lblSetupWarmupStatus);
        lblSetupWarmupEta = new TextBlock { Text = "", FontSize = 12, FontWeight = FontWeights.SemiBold };
        lblSetupWarmupEta.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        Grid.SetColumn(lblSetupWarmupEta, 1);
        swHeader.Children.Add(lblSetupWarmupEta);
        warmStack.Children.Add(swHeader);

        pbSetupWarmup = MakeProgressBar(8);
        pbSetupWarmup.Margin = new Thickness(0, 6, 0, 0);
        warmStack.Children.Add(pbSetupWarmup);
        warmStack.Children.Add(MakeWarmupHelperNote());

        txtWarmupLog = new TextBox
        {
            Height = 84,
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(8, 6, 8, 6),
            BorderThickness = new Thickness(1),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            IsReadOnly = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = "Ready. Click 'Warm Up Shaders & Pipelines' to precompile pipelines into cache\\."
        };
        txtWarmupLog.SetResourceReference(TextBox.BackgroundProperty, "BgInput");
        txtWarmupLog.SetResourceReference(TextBox.ForegroundProperty, "FgMuted");
        txtWarmupLog.SetResourceReference(TextBox.BorderBrushProperty, "BorderSub");
        warmStack.Children.Add(txtWarmupLog);
        sp.Children.Add(MakeCard(warmStack));

        lblSetupFeedback = new TextBlock { FontSize = 12, Margin = new Thickness(2, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        lblSetupFeedback.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        sp.Children.Add(lblSetupFeedback);

        sv.Content = sp;
        return sv;
    }

    private static TextBlock MakeWarmupHelperNote()
    {
        TextBlock note = new TextBlock
        {
            Text = "A game window will open briefly during GPU compilation and close automatically when done.",
            FontSize = 11,
            Opacity = 0.85,
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        return note;
    }

    // ==================== TAB 3: SAVES ====================
    private UIElement BuildSavesPage()
    {
        ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        StackPanel sp = new StackPanel();
        sp.Children.Add(MakeTitle("Saves", "Back up, restore, or import both saves and storage folders safely."));

        // Active Save Slot (kept as-is)
        StackPanel info = new StackPanel();
        info.Children.Add(MakeSectionLabel("ACTIVE SAVE SLOT (data\\7952987A)"));
        lblSaveStatus = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
        info.Children.Add(lblSaveStatus);

        lblBackupCount = new TextBlock { FontSize = 12 };
        lblBackupCount.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        info.Children.Add(lblBackupCount);

        StackPanel r1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        Button btnBk = MakeButton("Backup Saves", "Accent", "AccentFg", 130, 36, 12.5, true);
        btnBk.Click += delegate { BackupSaves(true); };
        r1.Children.Add(btnBk);

        Button btnRes = MakeButton("Restore Latest", "BgInput", "FgPrimary", 130, 36, 12.5, false);
        btnRes.Margin = new Thickness(10, 0, 0, 0);
        btnRes.Click += delegate { RestoreLatestBackup(); };
        r1.Children.Add(btnRes);

        Button btnDir = MakeButton("Open Saves Folder", "BgInput", "FgPrimary", 145, 36, 12.5, false);
        btnDir.Margin = new Thickness(10, 0, 0, 0);
        btnDir.Click += delegate { OpenSavesDir(); };
        r1.Children.Add(btnDir);

        info.Children.Add(r1);
        sp.Children.Add(MakeCard(info));

        // Import Saves card (clean 2 buttons, zero external fork names)
        StackPanel imp = new StackPanel();
        imp.Children.Add(MakeSectionLabel("IMPORT SAVES"));
        TextBlock impNote = new TextBlock
        {
            Text = "Automatically creates a safety backup before importing both saves\\ and storage\\ (skips incompatible settings.ini).",
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 14),
            TextWrapping = TextWrapping.Wrap
        };
        impNote.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        imp.Children.Add(impNote);

        StackPanel r2 = new StackPanel { Orientation = Orientation.Horizontal };
        Button btnAuto = MakeButton("Auto-Detect Global Saves", "BgInput", "FgPrimary", 205, 36, 12.5, true);
        btnAuto.Click += delegate { AutoImportSaves(); };
        r2.Children.Add(btnAuto);

        Button btnPick = MakeButton("Import Save Folder Manually", "BgInput", "FgPrimary", 215, 36, 12.5, false);
        btnPick.Margin = new Thickness(10, 0, 0, 0);
        btnPick.Click += delegate { ImportSavesFromPicker(); };
        r2.Children.Add(btnPick);

        imp.Children.Add(r2);
        sp.Children.Add(MakeCard(imp));

        lblSaveFeedback = new TextBlock { FontSize = 12, Margin = new Thickness(2, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        lblSaveFeedback.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        sp.Children.Add(lblSaveFeedback);

        sv.Content = sp;
        return sv;
    }

    // ==================== TAB 4: SETTINGS ====================
    private UIElement BuildSettingsPage()
    {
        DockPanel dock = new DockPanel();

        StackPanel top = new StackPanel();
        top.Children.Add(MakeTitle("Settings", "Every launcher flag, controls.ini setting, and in-game F10 option synced with settings.ini."));

        Grid searchGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

        txtSettingsSearch = new TextBox
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            FontSize = 12.5,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        txtSettingsSearch.SetResourceReference(TextBox.BackgroundProperty, "BgInput");
        txtSettingsSearch.SetResourceReference(TextBox.ForegroundProperty, "FgPrimary");
        txtSettingsSearch.SetResourceReference(TextBox.CaretBrushProperty, "FgPrimary");
        txtSettingsSearch.SetResourceReference(TextBox.BorderBrushProperty, "BorderSub");

        TextBlock searchPlaceholder = new TextBlock
        {
            Text = "Search all F10 / launcher settings (e.g. taa, fsr, bvh, shadow, water)...",
            FontSize = 12.5,
            Margin = new Thickness(12, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        searchPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");

        txtSettingsSearch.TextChanged += delegate
        {
            searchPlaceholder.Visibility = string.IsNullOrEmpty(txtSettingsSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (!suppressSync) ShowSettingsCategory(activeSettingsGroup);
        };
        searchGrid.Children.Add(txtSettingsSearch);
        searchGrid.Children.Add(searchPlaceholder);

        Button btnClearSearch = MakeButton("Clear", "BgCard", "FgPrimary", 68, 30, 12, false);
        btnClearSearch.Margin = new Thickness(8, 0, 0, 0);
        btnClearSearch.Click += delegate
        {
            if (!string.IsNullOrEmpty(txtSettingsSearch.Text))
            {
                txtSettingsSearch.Text = "";
                ShowSettingsCategory(activeSettingsGroup);
            }
        };
        Grid.SetColumn(btnClearSearch, 1);
        searchGrid.Children.Add(btnClearSearch);
        top.Children.Add(searchGrid);

        WrapPanel catBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        string[] cats = new string[]
        {
            "Launcher & Warmup", "Controls (M&K)", "Picture", "Frame Gen",
            "Distance & LOD", "Quality", "Shadows & RT", "Water & Reflections",
            "Textures", "All F10"
        };
        for (int i = 0; i < cats.Length; i++)
        {
            string cat = cats[i];
            Button cb = MakeButton(cat, "BgCard", "FgPrimary", 0, 29, 11.5, true);
            cb.Padding = new Thickness(11, 0, 11, 0);
            cb.Margin = new Thickness(0, 0, 6, 6);
            cb.Click += delegate { ShowSettingsCategory(cat); };
            settingsCatBtns[cat] = cb;
            catBar.Children.Add(cb);
        }
        top.Children.Add(catBar);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);

        StackPanel footer = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        Button btnPreset = MakeButton("RDNA 4 Recommended", "Accent", "AccentFg", 165, 34, 12, true);
        btnPreset.Click += delegate { ApplyRdna4Preset(); };
        footer.Children.Add(btnPreset);

        Button btnResetAll = MakeButton("Reset All F10 to Default", "BgCard", "FgPrimary", 175, 34, 12, false);
        btnResetAll.Margin = new Thickness(10, 0, 0, 0);
        btnResetAll.Click += delegate
        {
            if (MessageBox.Show("Reset in-game F10 settings back to launcher defaults?", "Reset F10 Settings",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            f10Values.Clear();
            f10Values["taa"] = "0";
            f10Values["vrs_enabled"] = "on";
            SaveSettingsIni();
            ShowSettingsCategory(activeSettingsGroup);
            RefreshAll();
        };
        footer.Children.Add(btnResetAll);

        Button btnReload = MakeButton("Reload INIs", "BgCard", "FgPrimary", 110, 34, 12, false);
        btnReload.Margin = new Thickness(10, 0, 0, 0);
        btnReload.Click += delegate
        {
            LoadSettingsIni();
            LoadControlsIni();
            ShowSettingsCategory(activeSettingsGroup);
            RefreshAll();
        };
        footer.Children.Add(btnReload);

        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);

        ScrollViewer sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        pnlSettingsContent = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        sv.Content = pnlSettingsContent;
        dock.Children.Add(sv);

        ShowSettingsCategory("Launcher & Warmup");
        return dock;
    }

    private static bool MatchesFilter(string filter, string a, string b, string c)
    {
        if (string.IsNullOrEmpty(filter)) return true;
        if (!string.IsNullOrEmpty(a) && a.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        if (!string.IsNullOrEmpty(b) && b.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        if (!string.IsNullOrEmpty(c) && c.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    private void ShowSettingsCategory(string category)
    {
        activeSettingsGroup = category;
        string filter = (txtSettingsSearch != null && txtSettingsSearch.Text != null) ? txtSettingsSearch.Text.Trim() : "";
        bool searching = filter.Length > 0;

        foreach (KeyValuePair<string, Button> kv in settingsCatBtns)
        {
            bool active = (!searching && kv.Key == category);
            kv.Value.SetResourceReference(Button.BackgroundProperty, active ? "Accent" : "BgCard");
            kv.Value.SetResourceReference(Button.ForegroundProperty, active ? "AccentFg" : "FgPrimary");
        }

        suppressSync = true;
        try
        {
            pnlSettingsContent.Children.Clear();
            f10Combos.Clear();

            if (searching || category == "Launcher & Warmup")
            {
                StackPanel card1 = new StackPanel();
                card1.Children.Add(MakeSectionLabel("CONSOLE, WARMUP & RUNTIME OPTIONS"));
                int c1Count = 0;
                if (MatchesFilter(filter, "Console Profile --console", consoleMode, ""))
                { card1.Children.Add(MakeComboRow("Console Profile (--console)", new string[] { "series-x", "series-s" }, consoleMode, delegate(string v) { consoleMode = v; SaveLauncherConfig(); RefreshAll(); })); c1Count++; }
                if (MatchesFilter(filter, "FPS Cap LARP_FRAME_RATE", fpsCap, ""))
                { card1.Children.Add(MakeComboRow("FPS Cap (LARP_FRAME_RATE)", FpsChoices, fpsCap, delegate(string v) { fpsCap = v; SaveLauncherConfig(); RefreshAll(); })); c1Count++; }
                if (MatchesFilter(filter, "Startup Display Mode LARP_DISPLAY_MODE", displayMode, ""))
                { card1.Children.Add(MakeComboRow("Startup Display Mode (LARP_DISPLAY_MODE)", new string[] { "borderless", "windowed", "fullscreen" }, displayMode, delegate(string v) { displayMode = v; SaveLauncherConfig(); })); c1Count++; }
                if (MatchesFilter(filter, "Shader Compile Threads LARP_PRELOAD_THREADS LARP_PRELOAD_CPU", preloadThreads, ""))
                { card1.Children.Add(MakeComboRow("Shader Compile Threads (LARP_PRELOAD_THREADS)", PreloadThreadChoices, preloadThreads, delegate(string v) { preloadThreads = v; SaveLauncherConfig(); RefreshAll(); })); c1Count++; }
                if (MatchesFilter(filter, "PSO Wait Limit LARP_PIPELINE_WAIT_MS", psoWait, ""))
                { card1.Children.Add(MakeComboRow("PSO Wait Limit (LARP_PIPELINE_WAIT_MS)", new string[] { "1", "8", "0" }, psoWait, delegate(string v) { psoWait = v; SaveLauncherConfig(); RefreshAll(); })); c1Count++; }
                if (MatchesFilter(filter, "Stream Budget MB --stream-budget", streamBudget, ""))
                { card1.Children.Add(MakeComboRow("Stream Budget MB (--stream-budget)", new string[] { "Auto", "2000", "2500", "3000", "4096" }, streamBudget, delegate(string v) { streamBudget = v; SaveLauncherConfig(); })); c1Count++; }
                if (MatchesFilter(filter, "Button Prompts LARP_PROMPTS", promptStyle, ""))
                { card1.Children.Add(MakeComboRow("Button Prompts (LARP_PROMPTS)", new string[] { "auto", "playstation", "keys", "xbox" }, promptStyle, delegate(string v) { promptStyle = v; SaveLauncherConfig(); })); c1Count++; }
                if (MatchesFilter(filter, "BVH Atomic Fences LARP_BVH_FENCES", bvhFences, ""))
                { card1.Children.Add(MakeComboRow("BVH Atomic Fences (LARP_BVH_FENCES)", new string[] { "Auto", "0", "1" }, bvhFences, delegate(string v) { bvhFences = v; SaveLauncherConfig(); })); c1Count++; }
                if (c1Count > 0) pnlSettingsContent.Children.Add(MakeCard(card1));

                StackPanel card2 = new StackPanel();
                card2.Children.Add(MakeSectionLabel("PERFORMANCE, DISPLAY & DIAGNOSTIC SWITCHES"));
                int c2Count = 0;
                if (MatchesFilter(filter, "Hardware Ray Tracing LARP_HW_RT", "", ""))
                { card2.Children.Add(MakeToggleRow("Hardware Ray Tracing (LARP_HW_RT)", hwRt, delegate(bool b) { hwRt = b; SaveLauncherConfig(); RefreshAll(); })); c2Count++; }
                if (MatchesFilter(filter, "Even Frame Pacing LARP_EVEN_PACING", "", ""))
                { card2.Children.Add(MakeToggleRow("Even Frame Pacing (LARP_EVEN_PACING)", evenPacing, delegate(bool b) { evenPacing = b; SaveLauncherConfig(); RefreshAll(); })); c2Count++; }
                if (MatchesFilter(filter, "Async In-World Shader Compile LARP_COMPILE_ASYNC", "", ""))
                { card2.Children.Add(MakeToggleRow("Async In-World Shader Compile (LARP_COMPILE_ASYNC)", asyncCompile, delegate(bool b) { asyncCompile = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Precompile Pipelines Before Menu LARP_PIPELINE_HOLD", "", ""))
                { card2.Children.Add(MakeToggleRow("Precompile Pipelines Before Menu (LARP_PIPELINE_HOLD=all)", holdAll, delegate(bool b) { holdAll = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Skip Empty Command Lists LARP_SKIP_EMPTY_LISTS", "", ""))
                { card2.Children.Add(MakeToggleRow("Skip Empty Command Lists (LARP_SKIP_EMPTY_LISTS)", skipEmpty, delegate(bool b) { skipEmpty = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Native HDR10 Output LARP_HDR", "", ""))
                { card2.Children.Add(MakeToggleRow("Native HDR10 Output (LARP_HDR)", hdrEnabled, delegate(bool b) { hdrEnabled = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Dynamic VRAM Governor LARP_DYNAMIC_VRAM", "", ""))
                { card2.Children.Add(MakeToggleRow("Dynamic VRAM Governor 8-10 GB (LARP_DYNAMIC_VRAM)", dynamicVram, delegate(bool b) { dynamicVram = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Startup Performance Overlay LARP_PERF_OVERLAY", "", ""))
                { card2.Children.Add(MakeToggleRow("Startup Performance Overlay (LARP_PERF_OVERLAY)", perfOverlay, delegate(bool b) { perfOverlay = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "GPU Crash Breadcrumbs DRED LARP_D3D12_DRED", "", ""))
                { card2.Children.Add(MakeToggleRow("GPU Crash Breadcrumbs / DRED (LARP_D3D12_DRED)", dredEnabled, delegate(bool b) { dredEnabled = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Disable 30s Title Watchdog LARP_TITLE_WATCHDOG", "", ""))
                { card2.Children.Add(MakeToggleRow("Disable 30s Title Watchdog (LARP_TITLE_WATCHDOG=0)", disableWatchdog, delegate(bool b) { disableWatchdog = b; SaveLauncherConfig(); })); c2Count++; }
                if (MatchesFilter(filter, "Silence Startup Advisor LARP_NO_ADVISOR", "", ""))
                { card2.Children.Add(MakeToggleRow("Silence Startup Advisor (LARP_NO_ADVISOR)", silentAdvisor, delegate(bool b) { silentAdvisor = b; SaveLauncherConfig(); })); c2Count++; }
                if (c2Count > 0) pnlSettingsContent.Children.Add(MakeCard(card2));

                if (!searching) return;
            }

            if (searching || category == "Controls (M&K)")
            {
                StackPanel ctrlCard = new StackPanel();
                ctrlCard.Children.Add(MakeSectionLabel("MOUSE, KEYBOARD & controls.ini"));
                int ctrlCount = 0;
                if (MatchesFilter(filter, "Input Mode LARP_CONTROLS", controlsMode, ""))
                { ctrlCard.Children.Add(MakeComboRow("Input Mode (LARP_CONTROLS)", new string[] { "auto", "mnk", "pad" }, controlsMode, delegate(string v) { controlsMode = v; SaveLauncherConfig(); })); ctrlCount++; }
                if (MatchesFilter(filter, "Mouse Sensitivity controls.ini", mouseSensitivity, ""))
                { ctrlCard.Children.Add(MakeComboRow("Mouse Sensitivity (controls.ini)", new string[] { "0.5", "0.75", "1.0", "1.25", "1.5", "2.0", "2.5", "3.0" }, mouseSensitivity, delegate(string v) { mouseSensitivity = v; SaveControlsIni(); })); ctrlCount++; }
                if (MatchesFilter(filter, "Invert Mouse Y controls.ini invert_y", "", ""))
                { ctrlCard.Children.Add(MakeToggleRow("Invert Mouse Y (controls.ini)", mouseInvertY, delegate(bool b) { mouseInvertY = b; SaveControlsIni(); })); ctrlCount++; }
                if (MatchesFilter(filter, "Invert Scroll Wheel controls.ini wheel_invert", "", ""))
                { ctrlCard.Children.Add(MakeToggleRow("Invert Scroll Wheel (controls.ini)", wheelInvert, delegate(bool b) { wheelInvert = b; SaveControlsIni(); })); ctrlCount++; }
                if (MatchesFilter(filter, "Vehicle Camera Auto-Center controls.ini vehicle_auto_center", "", ""))
                { ctrlCard.Children.Add(MakeToggleRow("Vehicle Camera Auto-Center (controls.ini)", vehicleAutoCenter, delegate(bool b) { vehicleAutoCenter = b; SaveControlsIni(); })); ctrlCount++; }
                if (!searching)
                {
                    StackPanel ctrlBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
                    Button btnEditCtrl = MakeButton("Open / Edit controls.ini", "BgInput", "FgPrimary", 175, 32, 12, false);
                    btnEditCtrl.Click += delegate { OpenControlsIni(); };
                    ctrlBtns.Children.Add(btnEditCtrl);
                    ctrlCard.Children.Add(ctrlBtns);
                }
                if (ctrlCount > 0) pnlSettingsContent.Children.Add(MakeCard(ctrlCard));
                if (!searching) return;
            }

            StackPanel f10Card = new StackPanel();
            string headerTitle = searching
                ? ("MATCHING F10 SETTINGS (\"" + filter + "\")")
                : (category == "All F10" ? "ALL IN-GAME F10 SETTINGS (settings.ini)" : ("IN-GAME F10 SETTINGS \u2014 " + category.ToUpper(CultureInfo.InvariantCulture)));
            f10Card.Children.Add(MakeSectionLabel(headerTitle));
            int f10Count = 0;
            for (int i = 0; i < AllF10Options.Length; i++)
            {
                F10Option opt = AllF10Options[i];
                if (!searching && category != "All F10" && opt.Group != category) continue;
                if (searching && !MatchesFilter(filter, opt.Label, opt.Key, opt.Group)) continue;

                string current = GetF10Value(opt.Key);
                string displayLabel = searching || category == "All F10" ? (opt.Label + "  [" + opt.Key + "]") : opt.Label;
                if (opt.Key == "frame_rate" && fpsCap != "Default (F10)")
                    displayLabel += " (Overridden by Launcher: " + fpsCap + ")";

                object[] rowChoices = (opt.Key == "upscaler_mode") ? (object[])BuildFsrQualityChoices() : (object[])opt.Choices;
                ComboBox cb;
                UIElement row = MakeComboRow(displayLabel, rowChoices, current, delegate(string v) { SetF10Value(opt.Key, v); }, out cb);
                f10Combos[opt.Key] = cb;
                f10Card.Children.Add(row);
                f10Count++;
            }
            if (f10Count > 0)
            {
                pnlSettingsContent.Children.Add(MakeCard(f10Card));
            }
            else if (pnlSettingsContent.Children.Count == 0)
            {
                TextBlock emptyTb = new TextBlock { Text = "No settings matched \"" + filter + "\".", FontSize = 13, Margin = new Thickness(4, 12, 0, 0) };
                emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                pnlSettingsContent.Children.Add(emptyTb);
            }
        }
        finally
        {
            suppressSync = false;
        }
    }

    // ==================== CORE ACTIONS ====================
    private void RefreshAll()
    {
        suppressSync = true;
        try
        {
            bool exeOk = !string.IsNullOrEmpty(gameExe) && File.Exists(gameExe);
            bool larpOk = File.Exists(System.IO.Path.Combine(baseDir, "bin", "larp.exe"));
            bool d3dOk = File.Exists(System.IO.Path.Combine(baseDir, "bin", "D3D12", "D3D12Core.dll"));
            bool shadersOk = HasFiles(System.IO.Path.Combine(baseDir, "bin", "shader-replace"), "*.dxil");
            bool fsrLoaderOk = File.Exists(System.IO.Path.Combine(baseDir, "bin", "fsr", "amd_fidelityfx_loader_dx12.dll"));
            bool fsrUpscalerOk = File.Exists(System.IO.Path.Combine(baseDir, "bin", "fsr", "amd_fidelityfx_upscaler_dx12.dll"));
            bool fsrFgOk = File.Exists(System.IO.Path.Combine(baseDir, "bin", "fsr", "amd_fidelityfx_framegeneration_dx12.dll"));
            bool fsrOk = fsrLoaderOk && fsrUpscalerOk;
            bool sdlOk = File.Exists(System.IO.Path.Combine(baseDir, "bin", "SDL3.dll"));

            string fsrDetail;
            bool fsrReady;
            string fsrLabel = GetDetectedFsrLabel(out fsrReady, out fsrDetail);
            if (lblPlayFsrBadge != null)
            {
                string upscalerChoice = GetF10Value("upscaler");
                if (string.Equals(upscalerChoice, "off", StringComparison.OrdinalIgnoreCase))
                {
                    lblPlayFsrBadge.Text = fsrLabel + " (Off)";
                    lblPlayFsrBadge.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                }
                else
                {
                    lblPlayFsrBadge.Text = fsrLabel;
                    lblPlayFsrBadge.SetResourceReference(TextBlock.ForegroundProperty, fsrReady ? "OkGreen" : "WarnAmber");
                }
                pillPlayFsrBadge.ToolTip = fsrDetail;
            }

            bool ready = exeOk && larpOk && d3dOk && shadersOk;
            if (dotSidebarStatus != null)
                dotSidebarStatus.SetResourceReference(Border.BackgroundProperty, ready ? "OkGreen" : "WarnAmber");
            if (lblSidebarStatus != null)
                lblSidebarStatus.Text = ready ? "Ready to Play" : "Setup Needed";

            for (int i = 0; i < playConsoleBtns.Count; i++)
            {
                bool active = ((string)playConsoleBtns[i].Tag == consoleMode);
                playConsoleBtns[i].SetResourceReference(Button.BackgroundProperty, active ? "Accent" : "BgInput");
                playConsoleBtns[i].SetResourceReference(Button.ForegroundProperty, active ? "AccentFg" : "FgPrimary");
                playConsoleBtns[i].SetResourceReference(Button.BorderBrushProperty, active ? "Accent" : "BorderSub");
            }

            for (int i = 0; i < playRtBtns.Count; i++)
            {
                bool active = (((string)playRtBtns[i].Tag == "1") == hwRt);
                playRtBtns[i].SetResourceReference(Button.BackgroundProperty, active ? "Accent" : "BgInput");
                playRtBtns[i].SetResourceReference(Button.ForegroundProperty, active ? "AccentFg" : "FgPrimary");
                playRtBtns[i].SetResourceReference(Button.BorderBrushProperty, active ? "Accent" : "BorderSub");
            }

            SelectComboValue(cmbQuickRes, GetF10Value("resolution"));
            RefreshDynamicFsrCombos();
            SelectComboValue(cmbQuickFps, fpsCap);
            SelectComboValue(cmbSetupThreads, preloadThreads);

            if (btnPlayWarmup != null)
                btnPlayWarmup.Content = warmupRunning ? "Cancel Warmup" : "Warm Up Shaders & Pipelines";
            if (btnSetupWarmup != null)
                btnSetupWarmup.Content = warmupRunning ? "Cancel Warmup" : "Warm Up Shaders & Pipelines";

            foreach (KeyValuePair<string, ComboBox> kv in f10Combos)
            {
                if (kv.Key != "upscaler_mode")
                    SelectComboValue(kv.Value, GetF10Value(kv.Key));
            }

            string resShow = GetF10Value("resolution");
            int outW, outH;
            GetEffectiveOutputResolution(out outW, out outH);
            string fsrRaw = GetF10Value("upscaler_mode");
            string fsrDisplay = string.Equals(GetF10Value("upscaler"), "off", StringComparison.OrdinalIgnoreCase)
                ? "Upscaler Off"
                : (fsrLabel + ": " + FormatFsrChoiceLabel(fsrRaw, outW, outH));
            string fpsShow = (fpsCap == "Default (F10)") ? ("F10 (" + GetF10Value("frame_rate") + ")") : (fpsCap + " FPS");
            if (lblPlaySummary != null)
            {
                lblPlaySummary.Text = (consoleMode == "series-x" ? "Series X" : "Series S")
                    + "  \u2022  " + fpsShow
                    + "  \u2022  " + (resShow == "default" ? ("Auto (" + outW + "x" + outH + ")") : resShow)
                    + "  \u2022  " + fsrDisplay
                    + "  \u2022  " + (hwRt ? "RT On" : "RT Off")
                    + (evenPacing ? "  \u2022  Even Pacing" : "");
            }

            if (lblPlayGameStatus != null)
            {
                lblPlayGameStatus.Text = exeOk ? gameDir : "Not configured \u2014 open Setup tab";
                lblPlayGameStatus.SetResourceReference(TextBlock.ForegroundProperty, exeOk ? "OkGreen" : "WarnAmber");
            }

            UpdateCacheLabels();

            if (txtGameDir != null && txtGameDir.Text != gameDir)
                txtGameDir.Text = gameDir;

            if (lblResolvedExe != null)
            {
                if (exeOk)
                {
                    lblResolvedExe.Text = "Detected executable: " + gameExe;
                    lblResolvedExe.SetResourceReference(TextBlock.ForegroundProperty, "OkGreen");
                }
                else
                {
                    lblResolvedExe.Text = "No game_scarlett_master.exe found yet. Click Select Folder and pick your unpacked game folder.";
                    lblResolvedExe.SetResourceReference(TextBlock.ForegroundProperty, "WarnAmber");
                }
            }

            if (pnlChecks != null)
            {
                pnlChecks.Children.Clear();
                AddCheckRow("Title executable (game_scarlett_master.exe)", exeOk, true);
                AddCheckRow("Runtime executable (bin\\larp.exe)", larpOk, true);
                AddCheckRow("D3D12 Agility SDK 1.620.2 (bin\\D3D12\\D3D12Core.dll)", d3dOk, true);
                AddCheckRow("Optimized HLSL Shaders (bin\\shader-replace\\*.dxil)", shadersOk, true);
                AddCheckRow("AMD FidelityFX Upscaler (" + fsrLabel + ")", fsrOk, false);
                AddCheckRow("AMD FSR Frame Generation (bin\\fsr\\amd_fidelityfx_framegeneration_dx12.dll)", fsrFgOk, false);
                AddCheckRow("SDL3 Controller Support (bin\\SDL3.dll)", sdlOk, false);
            }

            if (btnDownloadDlls != null)
                btnDownloadDlls.IsEnabled = !dllDownloadRunning;

            string saveRoot = System.IO.Path.Combine(baseDir, "data", "7952987A");
            string savesDir = System.IO.Path.Combine(saveRoot, "saves");
            string storageDir = System.IO.Path.Combine(saveRoot, "storage");
            bool hasSaves = Directory.Exists(savesDir);
            bool hasStorage = Directory.Exists(storageDir);
            if (lblSaveStatus != null)
            {
                if (hasSaves || hasStorage)
                {
                    DateTime mod = GetLatestWriteTime(hasSaves ? savesDir : storageDir);
                    if (hasSaves && hasStorage)
                    {
                        DateTime stMod = GetLatestWriteTime(storageDir);
                        if (stMod > mod) mod = stMod;
                    }
                    string partDesc = (hasSaves && hasStorage) ? "saves + storage ready" : (hasSaves ? "saves ready (no storage yet)" : "storage ready (no saves yet)");
                    lblSaveStatus.Text = "Active slot: " + partDesc + " (updated " + mod.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ")";
                    lblSaveStatus.SetResourceReference(TextBlock.ForegroundProperty, "OkGreen");
                }
                else
                {
                    lblSaveStatus.Text = "No local save yet \u2014 import existing saves or launch to start fresh.";
                    lblSaveStatus.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                }
            }

            string bkDir = System.IO.Path.Combine(baseDir, "data", "backups");
            string[] bkDirs = Directory.Exists(bkDir) ? Directory.GetDirectories(bkDir) : new string[0];
            Array.Sort(bkDirs, StringComparer.OrdinalIgnoreCase);
            if (lblBackupCount != null)
            {
                if (bkDirs.Length > 0)
                    lblBackupCount.Text = "Safety backups stored: " + bkDirs.Length + " (latest: " + System.IO.Path.GetFileName(bkDirs[bkDirs.Length - 1]) + ")";
                else
                    lblBackupCount.Text = "Safety backups stored: 0";
            }
        }
        finally
        {
            suppressSync = false;
        }
    }

    private void ApplyRdna4Preset()
    {
        consoleMode = "series-x";
        fpsCap = "60";
        psoWait = "1";
        hwRt = true;
        evenPacing = true;
        asyncCompile = true;
        holdAll = true;
        skipEmpty = true;
        bvhFences = "Auto";
        dynamicVram = false;

        f10Values["resolution"] = "3840x2160";
        f10Values["upscaler"] = "fsr";
        f10Values["upscaler_mode"] = "quality";
        f10Values["taa"] = "0";
        f10Values["vrs_enabled"] = "on";
        f10Values["lod_scale"] = "1.5";
        f10Values["frame_generation"] = "off";
        f10Values["antilag2"] = "off";

        SaveLauncherConfig();
        SaveSettingsIni();
        if (activeTab == "Settings")
            ShowSettingsCategory(activeSettingsGroup);
        RefreshAll();
        SetStatusText(lblPlayFeedback, "Applied RDNA 4 preset: Series X, 60 FPS, 4K FSR Quality, RT On, Even Pacing, Async Compile.", "OkGreen");
    }

    // ==================== AUTO-DOWNLOAD MISSING DLLS ====================
    private void StartMissingDllDownload()
    {
        if (dllDownloadRunning) return;

        string binDir = System.IO.Path.Combine(baseDir, "bin");
        string d3dDir = System.IO.Path.Combine(binDir, "D3D12");
        string fsrDir = System.IO.Path.Combine(binDir, "fsr");
        string licDir = System.IO.Path.Combine(baseDir, "licenses");

        bool needD3D = !File.Exists(System.IO.Path.Combine(d3dDir, "D3D12Core.dll")) ||
                       !File.Exists(System.IO.Path.Combine(d3dDir, "d3d12SDKLayers.dll"));
        bool needSdl = !File.Exists(System.IO.Path.Combine(binDir, "SDL3.dll"));
        bool needFsr = !File.Exists(System.IO.Path.Combine(fsrDir, "amd_fidelityfx_loader_dx12.dll")) ||
                       !File.Exists(System.IO.Path.Combine(fsrDir, "amd_fidelityfx_upscaler_dx12.dll")) ||
                       !File.Exists(System.IO.Path.Combine(fsrDir, "amd_fidelityfx_framegeneration_dx12.dll"));

        if (!needD3D && !needSdl && !needFsr)
        {
            SetStatusText(lblDllDownloadStatus, "All runtime DLLs (Agility SDK, SDL3, FidelityFX FSR) are already present.", "OkGreen");
            if (pbDllDownload != null) pbDllDownload.Visibility = Visibility.Collapsed;
            return;
        }

        dllDownloadRunning = true;
        if (btnDownloadDlls != null) btnDownloadDlls.IsEnabled = false;
        if (pbDllDownload != null)
        {
            pbDllDownload.Value = 0;
            pbDllDownload.Visibility = Visibility.Visible;
        }
        SetStatusText(lblDllDownloadStatus, "Preparing downloads...", "WarnAmber");

        ThreadPool.QueueUserWorkItem(delegate
        {
            string tempWork = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SanAmdDlls_" + Guid.NewGuid().ToString("N"));
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
                Directory.CreateDirectory(tempWork);
                Directory.CreateDirectory(binDir);
                Directory.CreateDirectory(d3dDir);
                Directory.CreateDirectory(fsrDir);
                Directory.CreateDirectory(licDir);

                List<string> installed = new List<string>();
                int totalTasks = (needD3D ? 1 : 0) + (needSdl ? 1 : 0) + (needFsr ? 1 : 0);
                int doneTasks = 0;

                if (needD3D)
                {
                    int idx = doneTasks;
                    ReportDllProgress("Downloading DirectX 12 Agility SDK 1.620.2...", (idx * 100) / totalTasks);
                    string d3dZip = System.IO.Path.Combine(tempWork, "d3d12.zip");
                    string d3dExt = System.IO.Path.Combine(tempWork, "d3d12");
                    DownloadFileWithProgress("https://www.nuget.org/api/v2/package/Microsoft.Direct3D.D3D12/1.620.2", d3dZip,
                        delegate(int pct) { ReportDllProgress("Downloading DirectX 12 Agility SDK... " + pct + "%", ((idx * 100) + pct) / totalTasks); });

                    ReportDllProgress("Extracting DirectX 12 Agility SDK...", ((idx * 100) + 95) / totalTasks);
                    ZipFile.ExtractToDirectory(d3dZip, d3dExt);
                    CopyRequiredFile(System.IO.Path.Combine(d3dExt, "build", "native", "bin", "x64", "D3D12Core.dll"), System.IO.Path.Combine(d3dDir, "D3D12Core.dll"));
                    CopyRequiredFile(System.IO.Path.Combine(d3dExt, "build", "native", "bin", "x64", "d3d12SDKLayers.dll"), System.IO.Path.Combine(d3dDir, "d3d12SDKLayers.dll"));
                    string d3dLic = System.IO.Path.Combine(d3dExt, "LICENSE.txt");
                    if (File.Exists(d3dLic))
                    {
                        File.Copy(d3dLic, System.IO.Path.Combine(d3dDir, "microsoft-d3d12-license.txt"), true);
                        File.Copy(d3dLic, System.IO.Path.Combine(licDir, "microsoft-d3d12-license.txt"), true);
                    }
                    installed.Add("D3D12 Agility SDK");
                    doneTasks++;
                }

                if (needSdl)
                {
                    int idx = doneTasks;
                    ReportDllProgress("Querying official SDL3 release...", (idx * 100) / totalTasks);
                    string sdlUrl = FindLatestGitHubAsset("https://api.github.com/repos/libsdl-org/SDL/releases?per_page=15", @"^release-3\.", @"^SDL3-.*-win32-x64\.zip$");
                    if (string.IsNullOrEmpty(sdlUrl))
                        throw new Exception("Could not locate an official SDL3 win32-x64 release package.");

                    string sdlZip = System.IO.Path.Combine(tempWork, "sdl3.zip");
                    string sdlExt = System.IO.Path.Combine(tempWork, "sdl3");
                    DownloadFileWithProgress(sdlUrl, sdlZip,
                        delegate(int pct) { ReportDllProgress("Downloading SDL3... " + pct + "%", ((idx * 100) + pct) / totalTasks); });

                    ReportDllProgress("Extracting SDL3...", ((idx * 100) + 95) / totalTasks);
                    ZipFile.ExtractToDirectory(sdlZip, sdlExt);
                    string sdlDll = FindFileRecursive(sdlExt, "SDL3.dll", false);
                    if (string.IsNullOrEmpty(sdlDll))
                        throw new Exception("SDL3.dll was not found inside the downloaded archive.");
                    File.Copy(sdlDll, System.IO.Path.Combine(binDir, "SDL3.dll"), true);
                    string sdlLic = FindFileRecursive(sdlExt, "LICENSE.txt", false);
                    if (!string.IsNullOrEmpty(sdlLic))
                        File.Copy(sdlLic, System.IO.Path.Combine(licDir, "SDL3-LICENSE.txt"), true);

                    installed.Add("SDL3");
                    doneTasks++;
                }

                if (needFsr)
                {
                    int idx = doneTasks;
                    ReportDllProgress("Querying official AMD FidelityFX SDK release...", (idx * 100) / totalTasks);
                    string ffxExt = System.IO.Path.Combine(tempWork, "ffx");
                    Directory.CreateDirectory(ffxExt);

                    List<string> missingFsr = new List<string>();
                    if (!File.Exists(System.IO.Path.Combine(fsrDir, "amd_fidelityfx_loader_dx12.dll")))
                        missingFsr.Add("amd_fidelityfx_loader_dx12.dll");
                    if (!File.Exists(System.IO.Path.Combine(fsrDir, "amd_fidelityfx_upscaler_dx12.dll")))
                        missingFsr.Add("amd_fidelityfx_upscaler_dx12.dll");
                    if (!File.Exists(System.IO.Path.Combine(fsrDir, "amd_fidelityfx_framegeneration_dx12.dll")))
                        missingFsr.Add("amd_fidelityfx_framegeneration_dx12.dll");

                    string ffxTag = null;
                    List<string> ffxUrls = new List<string>();
                    FindFidelityFxReleaseInfo("https://api.github.com/repos/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/releases?per_page=10", out ffxTag, ffxUrls);
                    if (string.IsNullOrEmpty(ffxTag) && ffxUrls.Count == 0)
                        throw new Exception("Could not locate an official AMD FidelityFX SDK release.");

                    bool gotSignedBinDirect = false;
                    if (!string.IsNullOrEmpty(ffxTag))
                    {
                        try
                        {
                            string rawBase = "https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK/" + ffxTag + "/Kits/FidelityFX";
                            for (int m = 0; m < missingFsr.Count; m++)
                            {
                                string dllName = missingFsr[m];
                                int fileIdx = m;
                                int fileCount = missingFsr.Count;
                                string dstTemp = System.IO.Path.Combine(ffxExt, dllName);
                                DownloadFileWithProgress(rawBase + "/signedbin/" + dllName, dstTemp,
                                    delegate(int pct)
                                    {
                                        int stepPct = ((fileIdx * 100) + pct) / fileCount;
                                        ReportDllProgress("Downloading AMD FSR (" + dllName + ")... " + pct + "%", ((idx * 100) + stepPct) / totalTasks);
                                    });
                            }
                            string dstLicMd = System.IO.Path.Combine(ffxExt, "license.md");
                            try
                            {
                                DownloadFileWithProgress(rawBase + "/docs/license.md", dstLicMd, delegate(int pct) { });
                                if (File.Exists(dstLicMd))
                                    File.Copy(dstLicMd, System.IO.Path.Combine(licDir, "FidelityFX-LICENSE.md"), true);
                            }
                            catch { }
                            for (int m = 0; m < missingFsr.Count; m++)
                                CopyRequiredFile(System.IO.Path.Combine(ffxExt, missingFsr[m]), System.IO.Path.Combine(fsrDir, missingFsr[m]));
                            gotSignedBinDirect = true;
                        }
                        catch
                        {
                            gotSignedBinDirect = false;
                        }
                    }

                    if (!gotSignedBinDirect)
                    {
                        if (ffxUrls.Count == 0)
                            throw new Exception("Could not locate an official AMD FidelityFX SDK release package.");

                        for (int u = 0; u < ffxUrls.Count; u++)
                        {
                            string ffxZip = System.IO.Path.Combine(tempWork, "ffx_" + u + ".zip");
                            string partExt = System.IO.Path.Combine(ffxExt, "part_" + u);
                            DownloadFileWithProgress(ffxUrls[u], ffxZip,
                                delegate(int pct) { ReportDllProgress("Downloading AMD FidelityFX SDK... " + pct + "%", ((idx * 100) + pct) / totalTasks); });
                            ReportDllProgress("Extracting AMD FidelityFX SDK...", ((idx * 100) + 95) / totalTasks);
                            ZipFile.ExtractToDirectory(ffxZip, partExt);
                            if (!string.IsNullOrEmpty(FindFileRecursive(partExt, "amd_fidelityfx_loader_dx12.dll", true)))
                                break;
                        }

                        for (int d = 0; d < missingFsr.Count; d++)
                        {
                            string found = FindFileRecursive(ffxExt, missingFsr[d], true);
                            if (string.IsNullOrEmpty(found))
                                found = FindFileRecursive(ffxExt, missingFsr[d], false);
                            if (string.IsNullOrEmpty(found))
                                throw new Exception("Downloaded FidelityFX package did not contain " + missingFsr[d]);
                            File.Copy(found, System.IO.Path.Combine(fsrDir, missingFsr[d]), true);
                        }
                        string ffxLic = FindFileRecursive(ffxExt, "license.md", false) ?? FindFileRecursive(ffxExt, "LICENSE.txt", false) ?? FindFileRecursive(ffxExt, "LICENSE", false);
                        if (!string.IsNullOrEmpty(ffxLic))
                        {
                            string licDst = ffxLic.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? "FidelityFX-LICENSE.md" : "FidelityFX-LICENSE.txt";
                            File.Copy(ffxLic, System.IO.Path.Combine(licDir, licDst), true);
                        }
                    }

                    installed.Add("AMD FidelityFX FSR");
                    doneTasks++;
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    dllDownloadRunning = false;
                    if (pbDllDownload != null) pbDllDownload.Value = 100;
                    SetStatusText(lblDllDownloadStatus, "Installed: " + string.Join(", ", installed.ToArray()) + ". Licenses saved to licenses\\.", "OkGreen");
                    RefreshAll();
                }));
            }
            catch (Exception ex)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    dllDownloadRunning = false;
                    if (pbDllDownload != null) pbDllDownload.Visibility = Visibility.Collapsed;
                    SetStatusText(lblDllDownloadStatus, "Download failed: " + ex.Message, "ErrRed");
                    RefreshAll();
                }));
            }
            finally
            {
                try { if (Directory.Exists(tempWork)) Directory.Delete(tempWork, true); } catch { }
            }
        });
    }

    private void ReportDllProgress(string text, int pct)
    {
        try
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                SetStatusText(lblDllDownloadStatus, text, "WarnAmber");
                if (pbDllDownload != null)
                {
                    pbDllDownload.Visibility = Visibility.Visible;
                    pbDllDownload.Value = Math.Max(0, Math.Min(100, pct));
                }
            }));
        }
        catch { }
    }

    private static void CopyRequiredFile(string src, string dst)
    {
        if (!File.Exists(src))
            throw new FileNotFoundException("Expected file missing inside package: " + System.IO.Path.GetFileName(src));
        File.Copy(src, dst, true);
    }

    private static string FindFileRecursive(string root, string fileName, bool preferX64Release)
    {
        string fallback = null;
        try
        {
            foreach (string f in Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories))
            {
                if (!preferX64Release) return f;
                if (f.IndexOf("x86", StringComparison.OrdinalIgnoreCase) < 0 &&
                    f.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) < 0 &&
                    f.IndexOf("Debug", StringComparison.OrdinalIgnoreCase) < 0)
                    return f;
                if (fallback == null) fallback = f;
            }
        }
        catch { }
        return fallback;
    }

    private static string HttpGetJson(string url)
    {
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "San-AMD-Enhanced-Launcher/1.0";
        req.Accept = "application/vnd.github+json";
        req.Timeout = 20000;
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
        using (Stream s = resp.GetResponseStream())
        using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
        {
            return sr.ReadToEnd();
        }
    }

    private static string FindLatestGitHubAsset(string apiUrl, string tagPattern, string assetPattern)
    {
        string json = HttpGetJson(apiUrl);
        JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        ArrayList releases = ser.Deserialize<ArrayList>(json);
        if (releases == null) return null;

        for (int i = 0; i < releases.Count; i++)
        {
            Dictionary<string, object> rel = releases[i] as Dictionary<string, object>;
            if (rel == null) continue;
            bool prerelease = rel.ContainsKey("prerelease") && Convert.ToBoolean(rel["prerelease"]);
            if (prerelease) continue;
            string tag = rel.ContainsKey("tag_name") ? Convert.ToString(rel["tag_name"]) : "";
            if (!string.IsNullOrEmpty(tagPattern) && !Regex.IsMatch(tag, tagPattern)) continue;

            ArrayList assets = rel.ContainsKey("assets") ? (rel["assets"] as ArrayList) : null;
            if (assets == null) continue;
            for (int a = 0; a < assets.Count; a++)
            {
                Dictionary<string, object> asset = assets[a] as Dictionary<string, object>;
                if (asset == null) continue;
                string name = asset.ContainsKey("name") ? Convert.ToString(asset["name"]) : "";
                if (Regex.IsMatch(name, assetPattern))
                    return asset.ContainsKey("browser_download_url") ? Convert.ToString(asset["browser_download_url"]) : null;
            }
        }
        return null;
    }

    private static void FindFidelityFxReleaseInfo(string apiUrl, out string chosenTag, List<string> urls)
    {
        chosenTag = null;
        string json = HttpGetJson(apiUrl);
        JavaScriptSerializer ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        ArrayList releases = ser.Deserialize<ArrayList>(json);
        if (releases == null) return;

        Dictionary<string, object> chosen = null;
        for (int i = 0; i < releases.Count; i++)
        {
            Dictionary<string, object> rel = releases[i] as Dictionary<string, object>;
            if (rel == null) continue;
            bool prerelease = rel.ContainsKey("prerelease") && Convert.ToBoolean(rel["prerelease"]);
            if (prerelease) continue;
            string tag = rel.ContainsKey("tag_name") ? Convert.ToString(rel["tag_name"]) : "";
            if (Regex.IsMatch(tag, @"^v?2\.")) { chosen = rel; chosenTag = tag; break; }
            if (chosen == null) { chosen = rel; chosenTag = tag; }
        }
        if (chosen == null) return;

        ArrayList assets = chosen.ContainsKey("assets") ? (chosen["assets"] as ArrayList) : null;
        if (assets != null)
        {
            for (int a = 0; a < assets.Count; a++)
            {
                Dictionary<string, object> asset = assets[a] as Dictionary<string, object>;
                if (asset == null) continue;
                string name = asset.ContainsKey("name") ? Convert.ToString(asset["name"]) : "";
                string dl = asset.ContainsKey("browser_download_url") ? Convert.ToString(asset["browser_download_url"]) : "";
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                    urls.Add(dl);
            }
        }
        string zipball = chosen.ContainsKey("zipball_url") ? Convert.ToString(chosen["zipball_url"]) : "";
        if (!string.IsNullOrEmpty(zipball))
            urls.Add(zipball);
    }

    private static void DownloadFileWithProgress(string url, string dstPath, Action<int> onProgress)
    {
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "San-AMD-Enhanced-Launcher/1.0";
        req.Timeout = 30000;
        req.ReadWriteTimeout = 30000;
        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
        using (Stream input = resp.GetResponseStream())
        using (FileStream output = new FileStream(dstPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            long total = resp.ContentLength;
            byte[] buf = new byte[65536];
            long readSoFar = 0;
            int lastPct = -1;
            int n;
            while ((n = input.Read(buf, 0, buf.Length)) > 0)
            {
                output.Write(buf, 0, n);
                readSoFar += n;
                if (total > 0)
                {
                    int pct = (int)Math.Min(100, (readSoFar * 100L) / total);
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        onProgress(pct);
                    }
                }
            }
            if (lastPct < 100) onProgress(100);
        }
    }

    // ==================== SHADER & PIPELINE WARMUP WITH SMOOTHED ETA ====================
    private void ToggleShaderWarmup()
    {
        if (warmupRunning)
        {
            StopWarmupIfRunning();
            SetWarmupUiState(false, "Warmup cancelled.", "", 0, "WarnAmber");
            SetStatusText(lblPlayFeedback, "Shader & pipeline warmup cancelled.", "WarnAmber");
            SetStatusText(lblSetupFeedback, "Shader & pipeline warmup cancelled.", "WarnAmber");
            AppendWarmupLog("Warmup cancelled by user.");
            RefreshAll();
            return;
        }

        string binDir = System.IO.Path.Combine(baseDir, "bin");
        string larpExe = System.IO.Path.Combine(binDir, "larp.exe");
        string d3dCore = System.IO.Path.Combine(binDir, "D3D12", "D3D12Core.dll");
        string shaderDir = System.IO.Path.Combine(binDir, "shader-replace");
        string fsrDir = System.IO.Path.Combine(binDir, "fsr");
        string cacheDir = System.IO.Path.Combine(baseDir, "cache");
        string dataDir = System.IO.Path.Combine(baseDir, "data");

        if (IsInsideLarpSourceRepo(baseDir))
        {
            MessageBox.Show("Run SanLauncher.exe from an external runtime directory (not inside the source repository).", "Invalid Location", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrEmpty(gameExe) || !File.Exists(gameExe))
        {
            MessageBox.Show("Select your unpacked game directory in Setup first.", "Game Directory Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
            SwitchTab("Setup");
            return;
        }
        if (!File.Exists(larpExe) || !File.Exists(d3dCore))
        {
            MessageBox.Show("Required runtime files in bin\\ are missing. Check Setup tab.", "Runtime Missing", MessageBoxButton.OK, MessageBoxImage.Error);
            SwitchTab("Setup");
            return;
        }

        try
        {
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(dataDir);
            SaveLauncherConfig();
            SaveSettingsIni();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not prepare warmup folders:\n" + ex.Message, "Warmup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        // Count baseline cached blobs & listed target from created-pipelines.bin (fallback ~60,000 initial menu batch)
        string blobsDir = System.IO.Path.Combine(cacheDir, "pipelines", "blobs");
        long initialBlobs = CountFilesQuick(blobsDir);
        long listedTarget = EstimateListedPipelinesCount(System.IO.Path.Combine(cacheDir, "pipelines", "created-pipelines.bin"));
        if (listedTarget < 1000) listedTarget = 60000;
        if (initialBlobs > listedTarget) listedTarget = initialBlobs;

        string args = "run --execute \"" + gameExe + "\" --console " + consoleMode;
        if (streamBudget != "Auto") args += " --stream-budget " + streamBudget;

        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = larpExe;
        psi.Arguments = args;
        psi.WorkingDirectory = binDir;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;

        psi.EnvironmentVariables["LARP_PIPELINE_HOLD"] = "all";
        if (preloadThreads != "Auto")
            psi.EnvironmentVariables["LARP_PRELOAD_THREADS"] = preloadThreads;
        psi.EnvironmentVariables["LARP_COMPILE_ASYNC"] = asyncCompile ? "1" : "0";
        psi.EnvironmentVariables["LARP_SKIP_EMPTY_LISTS"] = skipEmpty ? "1" : "0";
        psi.EnvironmentVariables["LARP_EVEN_PACING"] = evenPacing ? "1" : "0";
        psi.EnvironmentVariables["LARP_DISPLAY_MODE"] = "windowed";
        psi.EnvironmentVariables["LARP_HW_RT"] = hwRt ? "1" : "0";
        if (Directory.Exists(fsrDir)) psi.EnvironmentVariables["LARP_FSR_PATH"] = fsrDir;
        if (Directory.Exists(shaderDir)) psi.EnvironmentVariables["LARP_SHADER_REPLACE"] = shaderDir;
        if (File.Exists(System.IO.Path.Combine(binDir, "SDL3.dll"))) psi.EnvironmentVariables["LARP_SDL_PATH"] = binDir;
        psi.EnvironmentVariables["LARP_GAME_DIR"] = gameDir;
        psi.EnvironmentVariables["LARP_CACHE_DIR"] = cacheDir;
        psi.EnvironmentVariables["LARP_DATA_DIR"] = dataDir;

        try
        {
            Process p = new Process();
            p.StartInfo = psi;
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (!string.IsNullOrEmpty(e.Data)) OnWarmupLogLine(e.Data);
            };
            p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (!string.IsNullOrEmpty(e.Data)) OnWarmupLogLine(e.Data);
            };
            p.Exited += delegate
            {
                int code = -1;
                try { code = p.ExitCode; } catch { }
                OnWarmupExited(code);
            };

            lock (warmupLock)
            {
                warmupProcess = p;
                warmupRunning = true;
                warmupStartBlobs = initialBlobs;
                warmupLastBlobs = initialBlobs;
                warmupCurrentDone = 0;
                warmupTotalTarget = listedTarget;
                warmupSmoothedRate = 0.0;
                warmupStartUtc = DateTime.UtcNow;
                warmupLastSampleUtc = warmupStartUtc;
            }

            if (txtWarmupLog != null) txtWarmupLog.Clear();
            AppendWarmupLog("Starting shader & pipeline warmup (LARP_PIPELINE_HOLD=all, threads=" + preloadThreads + ")...");
            SetWarmupUiState(true, "Pipelines completed: 0 / " + listedTarget.ToString("N0", CultureInfo.InvariantCulture) + " (0%)  \u2022  Elapsed: 00:00", "ETA: Calculating...", 0, "FgPrimary");
            SetStatusText(lblPlayFeedback, "Warming up shaders & pipelines...", "WarnAmber");
            SetStatusText(lblSetupFeedback, "Warming up shaders & pipelines...", "WarnAmber");
            StartWarmupTimer();
            RefreshAll();

            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            lock (warmupLock)
            {
                warmupProcess = null;
                warmupRunning = false;
            }
            StopWarmupTimer();
            SetWarmupUiState(false, "Warmup failed to start: " + ex.Message, "", 0, "ErrRed");
            MessageBox.Show("Could not start shader warmup:\n" + ex.Message, "Warmup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            RefreshAll();
        }
    }

    private void OnWarmupLogLine(string line)
    {
        try
        {
            // Parse exact queued count if emitted: listed=83522 queued=83522
            Match mq = Regex.Match(line, @"queued=(\d+)");
            if (mq.Success)
            {
                long qVal;
                if (long.TryParse(mq.Groups[1].Value, out qVal) && qVal > 100)
                {
                    lock (warmupLock)
                    {
                        warmupTotalTarget = qVal;
                    }
                }
            }

            bool finishedHold = line.IndexOf("every queued one is made", StringComparison.OrdinalIgnoreCase) >= 0;

            Dispatcher.BeginInvoke(new Action(delegate
            {
                AppendWarmupLog(line);
                if (finishedHold && warmupRunning)
                {
                    long doneTotal = warmupTotalTarget;
                    int elapsedSec = Math.Max(1, (int)(DateTime.UtcNow - warmupStartUtc).TotalSeconds);
                    StopWarmupTimer();
                    CloseWarmupProcessCleanly();
                    SetWarmupUiState(true, "Warmup complete: " + doneTotal.ToString("N0", CultureInfo.InvariantCulture) + " / " + doneTotal.ToString("N0", CultureInfo.InvariantCulture) + " (100%) in " + FormatMmSs(elapsedSec), "", 100, "OkGreen");
                    SetStatusText(lblPlayFeedback, "Shader & pipeline warmup complete! Ready to play.", "OkGreen");
                    SetStatusText(lblSetupFeedback, "Shader & pipeline warmup complete! Ready to play.", "OkGreen");
                    TriggerCacheSizeScan();
                    RefreshAll();
                }
            }));
        }
        catch { }
    }

    private void CloseWarmupProcessCleanly()
    {
        Process target = null;
        lock (warmupLock)
        {
            target = warmupProcess;
            warmupRunning = false;
        }
        if (target == null) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                Thread.Sleep(1200);
                if (!target.HasExited)
                {
                    target.CloseMainWindow();
                    if (!target.WaitForExit(3000) && !target.HasExited)
                        target.Kill();
                }
            }
            catch { }
        });
    }

    private void OnWarmupExited(int exitCode)
    {
        try
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                bool wasRunning;
                long totalTarget;
                int elapsedSec = Math.Max(0, (int)(DateTime.UtcNow - warmupStartUtc).TotalSeconds);
                lock (warmupLock)
                {
                    wasRunning = warmupRunning;
                    totalTarget = warmupTotalTarget;
                    if (warmupProcess != null)
                    {
                        try { warmupProcess.Dispose(); } catch { }
                        warmupProcess = null;
                    }
                    warmupRunning = false;
                }
                StopWarmupTimer();
                if (wasRunning)
                {
                    if (exitCode == 0)
                    {
                        SetWarmupUiState(true, "Warmup complete: " + totalTarget.ToString("N0", CultureInfo.InvariantCulture) + " pipelines verified (" + FormatMmSs(elapsedSec) + ")", "", 100, "OkGreen");
                        SetStatusText(lblPlayFeedback, "Shader & pipeline warmup complete! Ready to play.", "OkGreen");
                        SetStatusText(lblSetupFeedback, "Shader & pipeline warmup complete!", "OkGreen");
                    }
                    else
                    {
                        SetWarmupUiState(true, "Warmup stopped (exit " + exitCode + ") after " + FormatMmSs(elapsedSec), "", 0, "WarnAmber");
                        SetStatusText(lblPlayFeedback, "Warmup exited (code " + exitCode + "). Check Setup warmup log.", "WarnAmber");
                        SetStatusText(lblSetupFeedback, "Warmup exited (code " + exitCode + ").", "WarnAmber");
                    }
                }
                TriggerCacheSizeScan();
                RefreshAll();
            }));
        }
        catch { }
    }

    private void StartWarmupTimer()
    {
        StopWarmupTimer();
        warmupTimer = new DispatcherTimer();
        warmupTimer.Interval = TimeSpan.FromSeconds(1);
        warmupTimer.Tick += delegate { PollWarmupProgress(); };
        warmupTimer.Start();
    }

    private void PollWarmupProgress()
    {
        if (!warmupRunning) { StopWarmupTimer(); return; }
        if (warmupCountingBlobs) return;
        warmupCountingBlobs = true;

        string blobsDir = System.IO.Path.Combine(baseDir, "cache", "pipelines", "blobs");
        ThreadPool.QueueUserWorkItem(delegate
        {
            long blobsNow = CountFilesQuick(blobsDir);
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    warmupCountingBlobs = false;
                    if (!warmupRunning) return;

                    DateTime now = DateTime.UtcNow;
                    double elapsed = (now - warmupStartUtc).TotalSeconds;
                    double dt = Math.Max(0.2, (now - warmupLastSampleUtc).TotalSeconds);

                    long newBlobs = Math.Max(0, blobsNow - warmupStartBlobs);
                    // On warm runs where blobs already existed on disk, report total verified/present up to target
                    long effectiveDone = (warmupStartBlobs > 1000) ? Math.Min(warmupTotalTarget, Math.Max(newBlobs, blobsNow)) : newBlobs;
                    if (effectiveDone > warmupTotalTarget && warmupTotalTarget > 0)
                        warmupTotalTarget = effectiveDone;

                    long delta = Math.Max(0, blobsNow - warmupLastBlobs);
                    warmupLastBlobs = blobsNow;
                    warmupLastSampleUtc = now;
                    warmupCurrentDone = effectiveDone;

                    double pct = warmupTotalTarget > 0 ? Math.Min(99.0, (effectiveDone * 100.0) / warmupTotalTarget) : 0.0;
                    double instRate = delta / dt;
                    double avgRate = elapsed > 0.5 ? (newBlobs / elapsed) : 0.0;
                    double sampleRate = (instRate > 0.1) ? (0.4 * instRate + 0.6 * avgRate) : avgRate;
                    if (sampleRate > 0.05)
                    {
                        if (warmupSmoothedRate <= 0.0) warmupSmoothedRate = sampleRate;
                        else warmupSmoothedRate = 0.25 * sampleRate + 0.75 * warmupSmoothedRate;
                    }

                    string etaText = "ETA: Calculating...";
                    if (elapsed >= 5.0 && pct > 1.0 && warmupSmoothedRate > 0.05 && effectiveDone < warmupTotalTarget)
                    {
                        long remaining = warmupTotalTarget - effectiveDone;
                        int etaSecs = Math.Max(1, (int)Math.Round(remaining / warmupSmoothedRate));
                        etaText = "ETA: ~" + FormatMmSs(etaSecs);
                    }

                    string statusText = "Pipelines completed: " + effectiveDone.ToString("N0", CultureInfo.InvariantCulture)
                        + " / " + warmupTotalTarget.ToString("N0", CultureInfo.InvariantCulture)
                        + " (" + pct.ToString("0", CultureInfo.InvariantCulture) + "%)  \u2022  Elapsed: " + FormatMmSs((int)elapsed);

                    SetWarmupUiState(true, statusText, etaText, pct, "FgPrimary");
                }));
            }
            catch
            {
                warmupCountingBlobs = false;
            }
        });
    }

    private void SetWarmupUiState(bool showPlayCard, string statusText, string etaText, double pct, string colorRes)
    {
        if (cardPlayWarmup != null)
            cardPlayWarmup.Visibility = showPlayCard ? Visibility.Visible : Visibility.Collapsed;
        if (lblPlayWarmupStatus != null) SetStatusText(lblPlayWarmupStatus, statusText, colorRes);
        if (lblPlayWarmupEta != null) lblPlayWarmupEta.Text = etaText;
        if (pbPlayWarmup != null) pbPlayWarmup.Value = Math.Max(0, Math.Min(100, pct));

        if (lblSetupWarmupStatus != null) SetStatusText(lblSetupWarmupStatus, statusText, colorRes);
        if (lblSetupWarmupEta != null) lblSetupWarmupEta.Text = etaText;
        if (pbSetupWarmup != null) pbSetupWarmup.Value = Math.Max(0, Math.Min(100, pct));
    }

    private static string FormatMmSs(int totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        int hrs = totalSeconds / 3600;
        int mins = (totalSeconds % 3600) / 60;
        int secs = totalSeconds % 60;
        if (hrs > 0)
            return hrs.ToString(CultureInfo.InvariantCulture) + ":" + mins.ToString("00", CultureInfo.InvariantCulture) + ":" + secs.ToString("00", CultureInfo.InvariantCulture);
        return mins.ToString("00", CultureInfo.InvariantCulture) + ":" + secs.ToString("00", CultureInfo.InvariantCulture);
    }

    private static long CountFilesQuick(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long count = 0;
        try
        {
            DirectoryInfo di = new DirectoryInfo(dir);
            foreach (FileInfo f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                count++;
        }
        catch { }
        return count;
    }

    private static long EstimateListedPipelinesCount(string createdBinPath)
    {
        if (!File.Exists(createdBinPath)) return 0;
        try
        {
            long count = 0;
            using (FileStream fs = new FileStream(createdBinPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (BinaryReader br = new BinaryReader(fs))
            {
                if (fs.Length < 8) return 0;
                fs.Seek(8, SeekOrigin.Begin); // skip "VICPSOS1"
                while (fs.Position + 4 <= fs.Length)
                {
                    uint len = br.ReadUInt32();
                    if (fs.Position + len > fs.Length) break;
                    fs.Seek(len, SeekOrigin.Current);
                    count++;
                }
            }
            return count;
        }
        catch { return 0; }
    }

    private void StopWarmupTimer()
    {
        if (warmupTimer != null)
        {
            try { warmupTimer.Stop(); } catch { }
            warmupTimer = null;
        }
    }

    private void StopWarmupIfRunning()
    {
        StopWarmupTimer();
        lock (warmupLock)
        {
            if (warmupProcess != null)
            {
                try
                {
                    if (!warmupProcess.HasExited)
                        warmupProcess.Kill();
                }
                catch { }
                try { warmupProcess.Dispose(); } catch { }
                warmupProcess = null;
            }
            warmupRunning = false;
        }
    }

    private void AppendWarmupLog(string line)
    {
        if (txtWarmupLog == null) return;
        if (txtWarmupLog.Text.Length > 24000)
            txtWarmupLog.Clear();
        txtWarmupLog.AppendText(line + Environment.NewLine);
        txtWarmupLog.ScrollToEnd();
    }

    // ==================== LAUNCH GAME ====================
    private void LaunchGame()
    {
        string binDir = System.IO.Path.Combine(baseDir, "bin");
        string larpExe = System.IO.Path.Combine(binDir, "larp.exe");
        string d3dCore = System.IO.Path.Combine(binDir, "D3D12", "D3D12Core.dll");
        string shaderDir = System.IO.Path.Combine(binDir, "shader-replace");
        string fsrDir = System.IO.Path.Combine(binDir, "fsr");
        string cacheDir = System.IO.Path.Combine(baseDir, "cache");
        string dataDir = System.IO.Path.Combine(baseDir, "data");

        if (IsInsideLarpSourceRepo(baseDir))
        {
            MessageBox.Show(
                "SanLauncher is running inside a larp source repository (.larp-root detected).\n" +
                "larp.exe refuses to write cache/data inside the source tree.\n\n" +
                "Run SanLauncher.exe from an external folder such as C:\\Games\\Llama-Runtime or the installed location.",
                "Invalid Runtime Location",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrEmpty(gameExe) || !File.Exists(gameExe))
        {
            MessageBox.Show("Select your unpacked game directory (containing game_scarlett_master.exe) in the Setup tab first.", "Game Directory Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
            SwitchTab("Setup");
            return;
        }
        if (!File.Exists(larpExe) || !File.Exists(d3dCore))
        {
            MessageBox.Show("Required runtime files in bin\\ are missing. Check the Setup tab.", "Incomplete Install", MessageBoxButton.OK, MessageBoxImage.Error);
            SwitchTab("Setup");
            return;
        }

        try
        {
            Directory.CreateDirectory(cacheDir);
            Directory.CreateDirectory(dataDir);
            SaveLauncherConfig();
            SaveSettingsIni();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not prepare runtime folders:\n" + ex.Message, "Launch Preparation Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        string args = "run --execute \"" + gameExe + "\" --console " + consoleMode;
        if (streamBudget != "Auto") args += " --stream-budget " + streamBudget;

        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = larpExe;
        psi.Arguments = args;
        psi.WorkingDirectory = binDir;
        psi.UseShellExecute = false;

        if (fpsCap == "Default (F10)") psi.EnvironmentVariables.Remove("LARP_FRAME_RATE");
        else psi.EnvironmentVariables["LARP_FRAME_RATE"] = fpsCap;

        if (string.Equals(GetF10Value("upscaler_mode"), "ultra quality", StringComparison.OrdinalIgnoreCase))
            psi.EnvironmentVariables["LARP_UPSCALER_SCALE"] = "0.7692";
        else
            psi.EnvironmentVariables.Remove("LARP_UPSCALER_SCALE");

        psi.EnvironmentVariables["LARP_HW_RT"] = hwRt ? "1" : "0";
        psi.EnvironmentVariables["LARP_DISPLAY_MODE"] = displayMode;
        psi.EnvironmentVariables["LARP_PROMPTS"] = promptStyle;
        psi.EnvironmentVariables["LARP_CONTROLS"] = controlsMode;
        psi.EnvironmentVariables["LARP_HDR"] = hdrEnabled ? "1" : "0";
        psi.EnvironmentVariables["LARP_EVEN_PACING"] = evenPacing ? "1" : "0";
        psi.EnvironmentVariables["LARP_COMPILE_ASYNC"] = asyncCompile ? "1" : "0";
        psi.EnvironmentVariables["LARP_SKIP_EMPTY_LISTS"] = skipEmpty ? "1" : "0";
        psi.EnvironmentVariables["LARP_DYNAMIC_VRAM"] = dynamicVram ? "1" : "0";
        psi.EnvironmentVariables["LARP_PERF_OVERLAY"] = perfOverlay ? "1" : "0";

        psi.EnvironmentVariables["LARP_PIPELINE_HOLD"] = holdAll ? "all" : "drawn";

        if (preloadThreads == "Auto") psi.EnvironmentVariables.Remove("LARP_PRELOAD_THREADS");
        else psi.EnvironmentVariables["LARP_PRELOAD_THREADS"] = preloadThreads;

        if (psoWait == "0") psi.EnvironmentVariables.Remove("LARP_PIPELINE_WAIT_MS");
        else psi.EnvironmentVariables["LARP_PIPELINE_WAIT_MS"] = psoWait;

        if (bvhFences == "Auto") psi.EnvironmentVariables.Remove("LARP_BVH_FENCES");
        else psi.EnvironmentVariables["LARP_BVH_FENCES"] = bvhFences;

        if (dredEnabled) psi.EnvironmentVariables["LARP_D3D12_DRED"] = "1";
        else psi.EnvironmentVariables.Remove("LARP_D3D12_DRED");

        if (disableWatchdog) psi.EnvironmentVariables["LARP_TITLE_WATCHDOG"] = "0";
        else psi.EnvironmentVariables.Remove("LARP_TITLE_WATCHDOG");

        if (silentAdvisor) psi.EnvironmentVariables["LARP_NO_ADVISOR"] = "1";
        else psi.EnvironmentVariables.Remove("LARP_NO_ADVISOR");

        if (Directory.Exists(fsrDir)) psi.EnvironmentVariables["LARP_FSR_PATH"] = fsrDir;
        if (Directory.Exists(shaderDir)) psi.EnvironmentVariables["LARP_SHADER_REPLACE"] = shaderDir;
        if (File.Exists(System.IO.Path.Combine(binDir, "SDL3.dll"))) psi.EnvironmentVariables["LARP_SDL_PATH"] = binDir;

        psi.EnvironmentVariables["LARP_GAME_DIR"] = gameDir;
        psi.EnvironmentVariables["LARP_CACHE_DIR"] = cacheDir;
        psi.EnvironmentVariables["LARP_DATA_DIR"] = dataDir;

        try
        {
            Process proc = Process.Start(psi);
            if (proc == null)
            {
                MessageBox.Show("Windows did not start larp.exe.", "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            SetStatusText(lblPlayFeedback, "Game launched (" + consoleMode + "). First boot compiles pipelines once.", "OkGreen");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Failed to launch larp.exe:\n" + ex.Message, "Launch Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BrowseGameDirectory()
    {
        try
        {
            using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Select your unpacked game folder (containing game_scarlett_master.exe)";
                if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
                    dlg.SelectedPath = gameDir;
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                System.Windows.Forms.DialogResult res = (hwnd != IntPtr.Zero) ? dlg.ShowDialog(new Win32Owner(hwnd)) : dlg.ShowDialog();
                if (res == System.Windows.Forms.DialogResult.OK)
                    SetGameDirectory(dlg.SelectedPath, true);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not open folder picker:\n" + ex.Message, "Folder Picker Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetGameDirectory(string pickedDir, bool warnIfMissing)
    {
        if (string.IsNullOrEmpty(pickedDir) || !Directory.Exists(pickedDir))
        {
            gameDir = pickedDir ?? "";
            gameExe = "";
            SaveLauncherConfig();
            RefreshAll();
            return;
        }

        string direct = System.IO.Path.Combine(pickedDir, "game_scarlett_master.exe");
        string found = File.Exists(direct) ? direct : FindExeRecursive(pickedDir, 3);

        if (!string.IsNullOrEmpty(found))
        {
            gameExe = found;
            gameDir = System.IO.Path.GetDirectoryName(found);
            SetStatusText(lblSetupFeedback, "Detected game_scarlett_master.exe cleanly.", "OkGreen");
        }
        else
        {
            gameDir = pickedDir;
            gameExe = "";
            if (warnIfMissing)
                MessageBox.Show("Could not find game_scarlett_master.exe inside:\n" + pickedDir, "Executable Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        SaveLauncherConfig();
        RefreshAll();
    }

    private void AutoValidateOrLocateGameExe()
    {
        if (!string.IsNullOrEmpty(gameExe) && File.Exists(gameExe))
        {
            if (string.IsNullOrEmpty(gameDir))
                gameDir = System.IO.Path.GetDirectoryName(gameExe);
            return;
        }
        if (!string.IsNullOrEmpty(gameDir) && Directory.Exists(gameDir))
        {
            string found = FindExeRecursive(gameDir, 3);
            if (!string.IsNullOrEmpty(found))
            {
                gameExe = found;
                gameDir = System.IO.Path.GetDirectoryName(found);
                return;
            }
        }
        string[] commonDirs = new string[]
        {
            baseDir,
            System.IO.Path.Combine(baseDir, "game"),
            @"C:\Games\Grand Theft Auto VI",
            @"C:\Games\GTA VI",
            @"C:\Games\GTAVI",
            @"D:\Games\Grand Theft Auto VI",
            @"D:\Games\GTA VI",
            @"D:\Games\GTAVI"
        };
        for (int i = 0; i < commonDirs.Length; i++)
        {
            if (!Directory.Exists(commonDirs[i])) continue;
            string hit = FindExeRecursive(commonDirs[i], 2);
            if (!string.IsNullOrEmpty(hit))
            {
                gameExe = hit;
                gameDir = System.IO.Path.GetDirectoryName(hit);
                SaveLauncherConfig();
                return;
            }
        }
    }

    private static string FindExeRecursive(string dir, int maxDepth)
    {
        if (maxDepth < 0) return null;
        try
        {
            string f = System.IO.Path.Combine(dir, "game_scarlett_master.exe");
            if (File.Exists(f)) return f;
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string hit = FindExeRecursive(sub, maxDepth - 1);
                if (hit != null) return hit;
            }
        }
        catch { }
        return null;
    }

    // ==================== SAVE MANAGEMENT ====================
    private bool BackupSaves(bool showFeedback)
    {
        string src = System.IO.Path.Combine(baseDir, "data", "7952987A");
        string srcSaves = System.IO.Path.Combine(src, "saves");
        string srcStorage = System.IO.Path.Combine(src, "storage");
        if (!Directory.Exists(srcSaves) && !Directory.Exists(srcStorage))
        {
            if (showFeedback) SetStatusText(lblSaveFeedback, "No local saves or storage found to back up yet.", "WarnAmber");
            return false;
        }
        try
        {
            string bkRoot = System.IO.Path.Combine(baseDir, "data", "backups");
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string dst = System.IO.Path.Combine(bkRoot, "backup-" + stamp);
            int suffix = 1;
            while (Directory.Exists(dst))
            {
                dst = System.IO.Path.Combine(bkRoot, "backup-" + stamp + "-" + suffix);
                suffix++;
            }
            if (Directory.Exists(srcSaves)) CopyDir(srcSaves, System.IO.Path.Combine(dst, "saves"));
            if (Directory.Exists(srcStorage)) CopyDir(srcStorage, System.IO.Path.Combine(dst, "storage"));
            if (showFeedback)
                SetStatusText(lblSaveFeedback, "Backup created: data\\backups\\" + System.IO.Path.GetFileName(dst), "OkGreen");
            RefreshAll();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Backup failed:\n" + ex.Message, "Backup Error", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void RestoreLatestBackup()
    {
        string bkRoot = System.IO.Path.Combine(baseDir, "data", "backups");
        if (!Directory.Exists(bkRoot))
        {
            SetStatusText(lblSaveFeedback, "No backups found in data\\backups.", "WarnAmber");
            return;
        }
        string[] dirs = Directory.GetDirectories(bkRoot);
        if (dirs.Length == 0)
        {
            SetStatusText(lblSaveFeedback, "No backups found in data\\backups.", "WarnAmber");
            return;
        }
        Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
        string latest = dirs[dirs.Length - 1];

        if (MessageBox.Show("Create a safety backup of current saves and restore '" + System.IO.Path.GetFileName(latest) + "'?",
            "Restore Saves", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            ImportFromResolvedRoot(latest, true);
    }

    private void AutoImportSaves()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string ownRoot = NormalizeDirPath(System.IO.Path.Combine(baseDir, "data", "7952987A"));
        List<string> candidates = new List<string>();

        try
        {
            if (Directory.Exists(local))
            {
                foreach (string appDir in Directory.GetDirectories(local))
                {
                    candidates.Add(System.IO.Path.Combine(appDir, "data", "7952987A"));
                    candidates.Add(System.IO.Path.Combine(appDir, "7952987A"));
                }
            }
            string gamesRoot = @"C:\Games";
            if (Directory.Exists(gamesRoot))
            {
                foreach (string gDir in Directory.GetDirectories(gamesRoot))
                {
                    candidates.Add(System.IO.Path.Combine(gDir, "data", "7952987A"));
                    candidates.Add(System.IO.Path.Combine(gDir, "7952987A"));
                }
            }
        }
        catch { }

        string best = null;
        DateTime bestTime = DateTime.MinValue;
        for (int i = 0; i < candidates.Count; i++)
        {
            string cand = candidates[i];
            if (string.Equals(NormalizeDirPath(cand), ownRoot, StringComparison.OrdinalIgnoreCase))
                continue;
            string s = System.IO.Path.Combine(cand, "saves");
            string st = System.IO.Path.Combine(cand, "storage");
            if (!Directory.Exists(s) && !Directory.Exists(st)) continue;

            DateTime t = Directory.Exists(s) ? GetLatestWriteTime(s) : GetLatestWriteTime(st);
            if (t > bestTime) { bestTime = t; best = cand; }
        }

        if (best == null)
        {
            MessageBox.Show("No external 7952987A save folders were detected in standard local paths.\nUse 'Import Save Folder Manually' to browse to any folder.",
                "Auto-Detect Global Saves", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show("Import saves and storage from:\n" + best + "\n\nExisting San AMD-Enhanced saves will be backed up first (incompatible settings.ini is skipped).",
            "Confirm Import", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            ImportFromResolvedRoot(best, true);
    }

    private void ImportSavesFromPicker()
    {
        try
        {
            using (System.Windows.Forms.FolderBrowserDialog dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Select a folder containing saves\\ and storage\\ (or a 7952987A / data folder)";
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                System.Windows.Forms.DialogResult res = (hwnd != IntPtr.Zero) ? dlg.ShowDialog(new Win32Owner(hwnd)) : dlg.ShowDialog();
                if (res != System.Windows.Forms.DialogResult.OK) return;

                string resolved = ResolveSaveRoot(dlg.SelectedPath);
                if (resolved == null)
                {
                    MessageBox.Show("No 'saves' or 'storage' folder found inside:\n" + dlg.SelectedPath, "Invalid Save Folder", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                string ownRoot = NormalizeDirPath(System.IO.Path.Combine(baseDir, "data", "7952987A"));
                if (string.Equals(NormalizeDirPath(resolved), ownRoot, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("That is already the active San AMD-Enhanced save folder.", "Same Folder", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                if (MessageBox.Show("Import saves and storage from:\n" + resolved + "\n\nExisting San AMD-Enhanced saves will be backed up first (incompatible settings.ini is skipped).",
                    "Confirm Import", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    ImportFromResolvedRoot(resolved, true);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Import picker failed:\n" + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string ResolveSaveRoot(string picked)
    {
        if (string.IsNullOrEmpty(picked) || !Directory.Exists(picked)) return null;
        if (Directory.Exists(System.IO.Path.Combine(picked, "saves")) || Directory.Exists(System.IO.Path.Combine(picked, "storage")))
            return picked;

        string folderName = System.IO.Path.GetFileName(picked.TrimEnd('\\', '/'));
        if (string.Equals(folderName, "saves", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(folderName, "storage", StringComparison.OrdinalIgnoreCase))
        {
            string parent = System.IO.Path.GetDirectoryName(picked.TrimEnd('\\', '/'));
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                return parent;
        }

        string n1 = System.IO.Path.Combine(picked, "7952987A");
        if (Directory.Exists(System.IO.Path.Combine(n1, "saves")) || Directory.Exists(System.IO.Path.Combine(n1, "storage")))
            return n1;

        string n2 = System.IO.Path.Combine(picked, "data", "7952987A");
        if (Directory.Exists(System.IO.Path.Combine(n2, "saves")) || Directory.Exists(System.IO.Path.Combine(n2, "storage")))
            return n2;

        return null;
    }

    private void ImportFromResolvedRoot(string sourceRoot, bool safetyBackup)
    {
        try
        {
            if (safetyBackup) BackupSaves(false);
            string dst = System.IO.Path.Combine(baseDir, "data", "7952987A");
            Directory.CreateDirectory(dst);

            string srcSaves = System.IO.Path.Combine(sourceRoot, "saves");
            string srcStorage = System.IO.Path.Combine(sourceRoot, "storage");
            if (!Directory.Exists(srcSaves) && !Directory.Exists(srcStorage))
            {
                MessageBox.Show("Source has neither saves\\ nor storage\\:\n" + sourceRoot, "Nothing to Import", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (Directory.Exists(srcSaves))
                ReplaceDirSafely(srcSaves, System.IO.Path.Combine(dst, "saves"));
            if (Directory.Exists(srcStorage))
                ReplaceDirSafely(srcStorage, System.IO.Path.Combine(dst, "storage"));

            SetStatusText(lblSaveFeedback, "Safely imported saves + storage from " + sourceRoot + " (settings.ini untouched).", "OkGreen");
            RefreshAll();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Import failed:\n" + ex.Message, "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void ReplaceDirSafely(string src, string dst)
    {
        string stage = dst + ".import_tmp";
        string old = dst + ".old_tmp";
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        if (Directory.Exists(old)) Directory.Delete(old, true);

        CopyDir(src, stage);
        try
        {
            if (Directory.Exists(dst)) Directory.Move(dst, old);
            Directory.Move(stage, dst);
            if (Directory.Exists(old)) Directory.Delete(old, true);
        }
        catch
        {
            if (!Directory.Exists(dst) && Directory.Exists(old))
            {
                try { Directory.Move(old, dst); } catch { }
            }
            if (Directory.Exists(stage))
            {
                try { Directory.Delete(stage, true); } catch { }
            }
            throw;
        }
    }

    private void OpenSavesDir()
    {
        string dir = System.IO.Path.Combine(baseDir, "data", "7952987A");
        try { Directory.CreateDirectory(dir); } catch { }
        SafeOpenPath("explorer.exe", dir);
    }

    private void OpenCrashLog()
    {
        string dir = System.IO.Path.Combine(baseDir, "data", "7952987A");
        string log = System.IO.Path.Combine(dir, "crashes.log");
        if (File.Exists(log))
        {
            SafeOpenPath("notepad.exe", log);
        }
        else
        {
            try { Directory.CreateDirectory(dir); } catch { }
            SafeOpenPath("explorer.exe", dir);
        }
    }

    private void ClearCache()
    {
        string cacheDir = System.IO.Path.Combine(baseDir, "cache");
        if (!Directory.Exists(cacheDir) || !HasAnyFile(cacheDir))
        {
            cachedCacheMb = 0;
            UpdateCacheLabels();
            SetStatusText(lblSetupFeedback, "Shader cache is already empty.", "FgMuted");
            return;
        }
        if (MessageBox.Show("Delete shader & pipeline cache? Next launch will rebuild it once.", "Clear Cache",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            try
            {
                Directory.Delete(cacheDir, true);
                Directory.CreateDirectory(cacheDir);
                cachedCacheMb = 0;
                UpdateCacheLabels();
                SetStatusText(lblSetupFeedback, "Shader & pipeline cache cleared.", "OkGreen");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Close the game before clearing cache:\n" + ex.Message, "Clear Cache Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private static void SafeOpenPath(string exe, string pathArg)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "\"" + pathArg + "\"";
            psi.UseShellExecute = true;
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not open:\n" + pathArg + "\n\n" + ex.Message, "Open Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ==================== CONTROLS.INI TWO-WAY SYNC ====================
    private string GetControlsIniPath(bool forWrite)
    {
        string rootIni = System.IO.Path.Combine(baseDir, "controls.ini");
        string dataIni = System.IO.Path.Combine(baseDir, "data", "7952987A", "controls.ini");
        string binIni = System.IO.Path.Combine(baseDir, "bin", "controls.ini");
        if (File.Exists(rootIni)) return rootIni;
        if (File.Exists(dataIni)) return dataIni;
        if (File.Exists(binIni)) return binIni;
        return forWrite ? dataIni : rootIni;
    }

    private void LoadControlsIni()
    {
        string path = GetControlsIniPath(false);
        if (!File.Exists(path)) return;
        try
        {
            string text = File.ReadAllText(path, Encoding.UTF8);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
            using (StringReader sr = new StringReader(text))
            {
                string raw;
                while ((raw = sr.ReadLine()) != null)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1);
                    int c = v.IndexOfAny(new char[] { ';', '#' });
                    if (c >= 0) v = v.Substring(0, c);
                    v = v.Trim();
                    if (k == "sensitivity" || k == "mouse_sensitivity") mouseSensitivity = v;
                    else if (k == "invert_y") mouseInvertY = (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "wheel_invert") wheelInvert = (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "vehicle_auto_center") vehicleAutoCenter = !(v == "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase));
                }
            }
        }
        catch { }
    }

    private void SaveControlsIni()
    {
        try
        {
            string path = GetControlsIniPath(true);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            List<string> lines;
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path, Encoding.UTF8);
                if (existing.Length > 0 && existing[0] == '\uFEFF') existing = existing.Substring(1);
                lines = new List<string>(existing.Replace("\r\n", "\n").Split('\n'));
                if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
            }
            else
            {
                lines = new List<string>();
                lines.Add("; Managed by San AMD-Enhanced Launcher (custom M&K bindings for larp)");
            }

            SetFlatIniLine(lines, "sensitivity", mouseSensitivity);
            SetFlatIniLine(lines, "invert_y", mouseInvertY ? "1" : "0");
            SetFlatIniLine(lines, "wheel_invert", wheelInvert ? "1" : "0");
            SetFlatIniLine(lines, "vehicle_auto_center", vehicleAutoCenter ? "1" : "0");

            string tmp = path + ".new";
            File.WriteAllText(tmp, string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch { }
    }

    private void OpenControlsIni()
    {
        string path = GetControlsIniPath(true);
        if (!File.Exists(path)) SaveControlsIni();
        SafeOpenPath("notepad.exe", path);
    }

    private static void SetFlatIniLine(List<string> lines, string key, string value)
    {
        string formatted = key + " = " + value;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            string t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#") || t.StartsWith("[")) continue;
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            string k = t.Substring(0, eq).Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = formatted;
                return;
            }
        }
        lines.Add(formatted);
    }

    // ==================== SETTINGS.INI TWO-WAY SYNC ====================
    private void ApplySilentDefaultsIfUnset()
    {
        if (!File.Exists(settingsIniPath))
        {
            f10Values["taa"] = "0";
            f10Values["vrs_enabled"] = "on";
            SaveSettingsIni();
        }
    }

    private string GetF10Value(string key)
    {
        string val;
        if (f10Values.TryGetValue(key, out val) && !string.IsNullOrEmpty(val))
            return val;
        return "default";
    }

    private void SetF10Value(string key, string val)
    {
        if (string.IsNullOrEmpty(val) || string.Equals(val, "default", StringComparison.OrdinalIgnoreCase))
            f10Values.Remove(key);
        else
            f10Values[key] = val;
        SaveSettingsIni();
        RefreshAll();
    }

    private void ReloadSettingsIniIfChanged()
    {
        try
        {
            if (!File.Exists(settingsIniPath)) return;
            DateTime writeUtc = File.GetLastWriteTimeUtc(settingsIniPath);
            if (writeUtc > lastIniWriteUtc)
            {
                LoadSettingsIni();
                if (activeTab == "Settings")
                    ShowSettingsCategory(activeSettingsGroup);
                RefreshAll();
            }
        }
        catch { }
    }

    private void LoadSettingsIni()
    {
        f10Values.Clear();
        unknownIniEntries.Clear();
        if (!File.Exists(settingsIniPath))
        {
            lastIniWriteUtc = DateTime.MinValue;
            return;
        }

        Dictionary<string, F10Option> known = new Dictionary<string, F10Option>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < AllF10Options.Length; i++)
            known[AllF10Options[i].Key] = AllF10Options[i];

        try
        {
            lastIniWriteUtc = File.GetLastWriteTimeUtc(settingsIniPath);
            string text = File.ReadAllText(settingsIniPath, Encoding.UTF8);
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text.Substring(1);

            using (StringReader sr = new StringReader(text))
            {
                string raw;
                while ((raw = sr.ReadLine()) != null)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1);
                    int commentIdx = v.IndexOfAny(new char[] { ';', '#' });
                    if (commentIdx >= 0) v = v.Substring(0, commentIdx);
                    v = v.Trim();

                    F10Option opt;
                    if (known.TryGetValue(k, out opt))
                    {
                        string normalized = NormalizeIniChoice(opt, v);
                        if (string.Equals(normalized, "default", StringComparison.OrdinalIgnoreCase))
                            f10Values.Remove(opt.Key);
                        else
                            f10Values[opt.Key] = normalized;
                    }
                    else
                    {
                        unknownIniEntries[k] = v;
                    }
                }
            }
        }
        catch { }
    }

    private static string NormalizeIniChoice(F10Option opt, string rawVal)
    {
        if (string.IsNullOrEmpty(rawVal) || string.Equals(rawVal, "default", StringComparison.OrdinalIgnoreCase))
            return "default";

        for (int i = 0; i < opt.Choices.Length; i++)
        {
            if (string.Equals(opt.Choices[i], rawVal, StringComparison.OrdinalIgnoreCase))
                return opt.Choices[i];
        }

        if (opt.Choices == OffOn || HasChoices(opt.Choices, "off", "on"))
        {
            if (rawVal == "0") return "off";
            if (rawVal == "1") return "on";
        }
        if (opt.Key == "upscaler")
        {
            if (rawVal == "0") return "off";
            if (rawVal == "2") return "fsr";
        }
        if (opt.Key == "frame_generator")
        {
            if (rawVal == "2") return "fsr";
        }
        if (opt.Key == "frame_generation")
        {
            if (rawVal == "0") return "off";
            if (rawVal == "1") return "2x";
            if (rawVal == "2") return "3x";
            if (rawVal == "3") return "4x";
        }
        if (opt.Key == "texture_detail")
        {
            if (rawVal == "0") return "full";
            if (rawVal == "1") return "1 level down";
            if (rawVal == "2") return "2 levels down";
        }
        if (opt.Choices == Qual4)
        {
            if (rawVal == "0") return "low";
            if (rawVal == "1") return "medium";
            if (rawVal == "2") return "high";
            if (rawVal == "3") return "ultra";
        }
        return rawVal;
    }

    private static bool HasChoices(string[] choices, string a, string b)
    {
        bool hasA = false, hasB = false;
        for (int i = 0; i < choices.Length; i++)
        {
            if (choices[i] == a) hasA = true;
            if (choices[i] == b) hasB = true;
        }
        return hasA && hasB;
    }

    private void SaveSettingsIni()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(settingsIniPath));
            List<string> lines;
            if (File.Exists(settingsIniPath))
            {
                string existing = File.ReadAllText(settingsIniPath, Encoding.UTF8);
                if (existing.Length > 0 && existing[0] == '\uFEFF')
                    existing = existing.Substring(1);
                lines = new List<string>(existing.Replace("\r\n", "\n").Split('\n'));
                if (lines.Count > 0 && lines[lines.Count - 1] == "")
                    lines.RemoveAt(lines.Count - 1);

                for (int i = 0; i < AllF10Options.Length; i++)
                {
                    F10Option opt = AllF10Options[i];
                    string val = GetF10Value(opt.Key);
                    SetIniLineInPlace(lines, opt.Key, val, opt.Section);
                }
            }
            else
            {
                lines = new List<string>();
                lines.Add("; Managed by San AMD-Enhanced Launcher (synced two-way with in-game F10 menu)");
                lines.Add("");
                lines.Add("[picture]");
                for (int i = 0; i < AllF10Options.Length; i++)
                {
                    if (AllF10Options[i].Section == "picture")
                        lines.Add(AllF10Options[i].Key + " = " + GetF10Value(AllF10Options[i].Key));
                }
                lines.Add("");
                lines.Add("[untested]");
                for (int i = 0; i < AllF10Options.Length; i++)
                {
                    if (AllF10Options[i].Section == "untested")
                        lines.Add(AllF10Options[i].Key + " = " + GetF10Value(AllF10Options[i].Key));
                }
                foreach (KeyValuePair<string, string> kv in unknownIniEntries)
                    lines.Add(kv.Key + " = " + kv.Value);
            }

            string tmp = settingsIniPath + ".new";
            File.WriteAllText(tmp, string.Join("\n", lines.ToArray()) + "\n", new UTF8Encoding(false));
            if (File.Exists(settingsIniPath))
                File.Replace(tmp, settingsIniPath, null);
            else
                File.Move(tmp, settingsIniPath);
            lastIniWriteUtc = File.GetLastWriteTimeUtc(settingsIniPath);
        }
        catch { }
    }

    private static void SetIniLineInPlace(List<string> lines, string key, string value, string section)
    {
        string formatted = key + " = " + value;
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            string t = lines[i].Trim();
            if (t.Length == 0 || t.StartsWith(";") || t.StartsWith("#") || t.StartsWith("[")) continue;
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            string k = t.Substring(0, eq).Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = formatted;
                return;
            }
        }

        string header = "[" + section + "]";
        int secStart = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (string.Equals(lines[i].Trim(), header, StringComparison.OrdinalIgnoreCase))
            {
                secStart = i;
                break;
            }
        }

        if (secStart >= 0)
        {
            int secEnd = lines.Count;
            for (int i = secStart + 1; i < lines.Count; i++)
            {
                if (lines[i].Trim().StartsWith("["))
                {
                    secEnd = i;
                    break;
                }
            }
            int insertAfter = secStart;
            for (int i = secEnd - 1; i > secStart; i--)
            {
                string t = lines[i].Trim();
                if (t.Length > 0 && !t.StartsWith(";") && !t.StartsWith("#") && t.IndexOf('=') > 0)
                {
                    insertAfter = i;
                    break;
                }
            }
            lines.Insert(insertAfter + 1, formatted);
        }
        else
        {
            lines.Add("");
            lines.Add(header);
            lines.Add(formatted);
        }
    }

    // ==================== LAUNCHER.CFG PERSISTENCE ====================
    private void SaveLauncherConfig()
    {
        try
        {
            File.WriteAllLines(cfgPath, new string[] {
                "dark_mode=" + (darkMode ? "1" : "0"),
                "game_dir=" + gameDir,
                "game_exe=" + gameExe,
                "console=" + consoleMode,
                "fps=" + fpsCap,
                "display=" + displayMode,
                "pso=" + psoWait,
                "preload_threads=" + preloadThreads,
                "budget=" + streamBudget,
                "prompts=" + promptStyle,
                "controls=" + controlsMode,
                "bvh_fences=" + bvhFences,
                "hw_rt=" + (hwRt ? "1" : "0"),
                "hdr=" + (hdrEnabled ? "1" : "0"),
                "even_pacing=" + (evenPacing ? "1" : "0"),
                "async_compile=" + (asyncCompile ? "1" : "0"),
                "hold_all=" + (holdAll ? "1" : "0"),
                "skip_empty=" + (skipEmpty ? "1" : "0"),
                "dynamic_vram=" + (dynamicVram ? "1" : "0"),
                "perf_overlay=" + (perfOverlay ? "1" : "0"),
                "dred=" + (dredEnabled ? "1" : "0"),
                "disable_watchdog=" + (disableWatchdog ? "1" : "0"),
                "silent_advisor=" + (silentAdvisor ? "1" : "0")
            }, new UTF8Encoding(false));
        }
        catch { }
    }

    private void LoadLauncherConfig()
    {
        if (!File.Exists(cfgPath)) return;
        try
        {
            foreach (string raw in File.ReadAllLines(cfgPath, Encoding.UTF8))
            {
                int idx = raw.IndexOf('=');
                if (idx <= 0) continue;
                string k = raw.Substring(0, idx).Trim();
                string v = raw.Substring(idx + 1).Trim();
                if (k == "dark_mode") darkMode = (v == "1");
                else if (k == "game_dir") gameDir = v;
                else if (k == "game_exe") gameExe = v;
                else if (k == "console" && (v == "series-x" || v == "series-s")) consoleMode = v;
                else if (k == "fps")
                {
                    if (v == "Unlimited" || v == "Default (F10)") fpsCap = "Default (F10)";
                    else if (v == "30" || v == "40" || v == "45" || v == "60" || v == "120" || v == "240") fpsCap = v;
                }
                else if (k == "display" && (v == "borderless" || v == "windowed" || v == "fullscreen")) displayMode = v;
                else if (k == "pso" && (v == "0" || v == "1" || v == "8")) psoWait = v;
                else if (k == "preload_threads" && (v == "Auto" || v == "low" || v == "medium" || v == "high" || v == "max")) preloadThreads = v;
                else if (k == "budget" && (v == "Auto" || v == "2000" || v == "2500" || v == "3000" || v == "4096")) streamBudget = v;
                else if (k == "prompts" && (v == "auto" || v == "playstation" || v == "keys" || v == "xbox")) promptStyle = v;
                else if (k == "controls" && (v == "auto" || v == "mnk" || v == "pad")) controlsMode = v;
                else if (k == "bvh_fences" && (v == "Auto" || v == "0" || v == "1")) bvhFences = v;
                else if (k == "hw_rt") hwRt = (v == "1");
                else if (k == "hdr") hdrEnabled = (v == "1");
                else if (k == "even_pacing") evenPacing = (v == "1");
                else if (k == "async_compile") asyncCompile = (v == "1");
                else if (k == "hold_all") holdAll = (v == "1");
                else if (k == "skip_empty") skipEmpty = (v == "1");
                else if (k == "dynamic_vram") dynamicVram = (v == "1");
                else if (k == "perf_overlay") perfOverlay = (v == "1");
                else if (k == "dred") dredEnabled = (v == "1");
                else if (k == "disable_watchdog") disableWatchdog = (v == "1");
                else if (k == "silent_advisor") silentAdvisor = (v == "1");
            }
        }
        catch { }
    }

    // ==================== STYLED UI BUILDERS ====================
    private UIElement MakeComboRow(string label, object[] items, string selected, Action<string> onChange)
    {
        ComboBox unused;
        return MakeComboRow(label, items, selected, onChange, out unused);
    }

    private UIElement MakeComboRow(string label, object[] items, string selected, Action<string> onChange, out ComboBox combo)
    {
        Grid g = new Grid { Margin = new Thickness(0, 7, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(225) });

        TextBlock tb = new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0), TextWrapping = TextWrapping.Wrap };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        g.Children.Add(tb);

        ComboBox cb = MakeCombo(items);
        SelectComboValue(cb, selected);
        cb.SelectionChanged += delegate
        {
            if (suppressSync || cb.SelectedItem == null) return;
            onChange(GetComboRawValue(cb));
        };
        Grid.SetColumn(cb, 1);
        g.Children.Add(cb);
        combo = cb;
        return g;
    }

    private UIElement MakeToggleRow(string label, bool initial, Action<bool> onChange)
    {
        Grid g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

        TextBlock tb = new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        g.Children.Add(tb);

        CheckBox cb = MakeSwitch(initial);
        cb.HorizontalAlignment = HorizontalAlignment.Right;
        cb.Checked += delegate { if (!suppressSync) onChange(true); };
        cb.Unchecked += delegate { if (!suppressSync) onChange(false); };
        g.Children.Add(cb);
        Grid.SetColumn(cb, 1);
        return g;
    }

    private ProgressBar MakeProgressBar(double height)
    {
        ControlTemplate tpl = new ControlTemplate(typeof(ProgressBar));
        FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));
        root.Name = "TemplateRoot";

        FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border));
        track.Name = "PART_Track";
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(height / 2.0));
        track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        track.SetResourceReference(Border.BackgroundProperty, "BgInput");
        track.SetResourceReference(Border.BorderBrushProperty, "BorderSub");
        root.AppendChild(track);

        FrameworkElementFactory ind = new FrameworkElementFactory(typeof(Border));
        ind.Name = "PART_Indicator";
        ind.SetValue(Border.CornerRadiusProperty, new CornerRadius(height / 2.0));
        ind.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        ind.SetResourceReference(Border.BackgroundProperty, "Accent");
        root.AppendChild(ind);

        tpl.VisualTree = root;

        ProgressBar pb = new ProgressBar
        {
            Height = height,
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Template = tpl
        };
        return pb;
    }

    private CheckBox MakeSwitch(bool isChecked)
    {
        ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
        FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border));
        track.Name = "Track";
        track.SetValue(Border.WidthProperty, 44.0);
        track.SetValue(Border.HeightProperty, 24.0);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        track.SetResourceReference(Border.BackgroundProperty, "SwitchTrackOff");
        track.SetResourceReference(Border.BorderBrushProperty, "SwitchTrackBorderOff");

        FrameworkElementFactory knob = new FrameworkElementFactory(typeof(Border));
        knob.Name = "Knob";
        knob.SetValue(Border.WidthProperty, 18.0);
        knob.SetValue(Border.HeightProperty, 18.0);
        knob.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        knob.SetResourceReference(Border.BackgroundProperty, "SwitchKnob");
        knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        knob.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
        track.AppendChild(knob);

        Trigger hoverTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrig.Setters.Add(new Setter(Border.BorderBrushProperty, DynRes("Accent"), "Track"));
        tpl.Triggers.Add(hoverTrig);

        Trigger checkedTrig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, DynRes("Accent"), "Track"));
        checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, DynRes("Accent"), "Track"));
        checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.White, "Knob"));
        checkedTrig.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Knob"));
        tpl.Triggers.Add(checkedTrig);

        Trigger disabledTrig = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5, "Track"));
        tpl.Triggers.Add(disabledTrig);

        tpl.VisualTree = track;

        return new CheckBox { IsChecked = isChecked, Cursor = Cursors.Hand, FocusVisualStyle = null, Template = tpl };
    }

    private ComboBox MakeCombo(object[] items)
    {
        ControlTemplate toggleTpl = new ControlTemplate(typeof(ToggleButton));
        FrameworkElementFactory tBd = new FrameworkElementFactory(typeof(Border));
        tBd.Name = "ComboBd";
        tBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        tBd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        tBd.SetResourceReference(Border.BackgroundProperty, "BgInput");
        tBd.SetResourceReference(Border.BorderBrushProperty, "BorderSub");

        FrameworkElementFactory arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        arrow.Name = "ComboArrow";
        arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0,0 L 4,4 L 8,0"));
        arrow.SetValue(Shape.StrokeThicknessProperty, 1.6);
        arrow.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
        arrow.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
        arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 11, 0));
        arrow.SetResourceReference(Shape.StrokeProperty, "FgMuted");
        tBd.AppendChild(arrow);

        Trigger tHov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        tHov.Setters.Add(new Setter(Border.BackgroundProperty, DynRes("BgHover"), "ComboBd"));
        tHov.Setters.Add(new Setter(Border.BorderBrushProperty, DynRes("BorderStrong"), "ComboBd"));
        tHov.Setters.Add(new Setter(Shape.StrokeProperty, DynRes("FgPrimary"), "ComboArrow"));
        toggleTpl.Triggers.Add(tHov);

        Trigger tOpen = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        tOpen.Setters.Add(new Setter(Border.BorderBrushProperty, DynRes("Accent"), "ComboBd"));
        tOpen.Setters.Add(new Setter(Shape.StrokeProperty, DynRes("Accent"), "ComboArrow"));
        toggleTpl.Triggers.Add(tOpen);

        toggleTpl.VisualTree = tBd;

        ControlTemplate cbTpl = new ControlTemplate(typeof(ComboBox));
        FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));

        FrameworkElementFactory toggle = new FrameworkElementFactory(typeof(ToggleButton));
        toggle.SetValue(Control.TemplateProperty, toggleTpl);
        toggle.SetValue(Control.FocusableProperty, false);
        toggle.SetValue(ButtonBase.ClickModeProperty, ClickMode.Press);
        toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding("IsDropDownOpen")
        {
            Mode = BindingMode.TwoWay,
            RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent)
        });
        root.AppendChild(toggle);

        FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.Name = "ContentSite";
        cp.SetValue(ContentPresenter.IsHitTestVisibleProperty, false);
        cp.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
        cp.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
        cp.SetValue(ContentPresenter.ContentStringFormatProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemStringFormatProperty));
        cp.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 26, 0));
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        root.AppendChild(cp);

        FrameworkElementFactory popup = new FrameworkElementFactory(typeof(Popup));
        popup.Name = "PART_Popup";
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetValue(Popup.FocusableProperty, false);
        popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);
        popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));

        FrameworkElementFactory dropBd = new FrameworkElementFactory(typeof(Border));
        dropBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        dropBd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        dropBd.SetValue(Border.PaddingProperty, new Thickness(3));
        dropBd.SetValue(FrameworkElement.MinWidthProperty, new TemplateBindingExtension(FrameworkElement.ActualWidthProperty));
        dropBd.SetValue(FrameworkElement.MaxHeightProperty, 260.0);
        dropBd.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 0));
        dropBd.SetResourceReference(Border.BackgroundProperty, "BgCard");
        dropBd.SetResourceReference(Border.BorderBrushProperty, "BorderStrong");

        FrameworkElementFactory scroller = new FrameworkElementFactory(typeof(ScrollViewer));
        scroller.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroller.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroller.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        FrameworkElementFactory itemsPres = new FrameworkElementFactory(typeof(ItemsPresenter));
        itemsPres.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Contained);
        scroller.AppendChild(itemsPres);
        dropBd.AppendChild(scroller);
        popup.AppendChild(dropBd);
        root.AppendChild(popup);
        cbTpl.VisualTree = root;

        ControlTemplate itemTpl = new ControlTemplate(typeof(ComboBoxItem));
        FrameworkElementFactory itemBd = new FrameworkElementFactory(typeof(Border));
        itemBd.Name = "ItemBd";
        itemBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        itemBd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        itemBd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        itemBd.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
        FrameworkElementFactory itemCp = new FrameworkElementFactory(typeof(ContentPresenter));
        itemCp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        itemCp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        itemBd.AppendChild(itemCp);
        itemTpl.VisualTree = itemBd;

        Style itemStyle = new Style(typeof(ComboBoxItem));
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTpl));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, DynRes("FgPrimary")));
        itemStyle.Setters.Add(new Setter(FrameworkElement.CursorProperty, Cursors.Hand));
        itemStyle.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));

        Trigger hi = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
        hi.Setters.Add(new Setter(Control.BackgroundProperty, DynRes("BgHover")));
        hi.Setters.Add(new Setter(Control.ForegroundProperty, DynRes("FgPrimary")));
        itemStyle.Triggers.Add(hi);

        Trigger sel = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
        sel.Setters.Add(new Setter(Control.BackgroundProperty, DynRes("Accent")));
        sel.Setters.Add(new Setter(Control.ForegroundProperty, DynRes("AccentFg")));
        itemStyle.Triggers.Add(sel);

        ComboBox cb = new ComboBox
        {
            Height = 32,
            FontSize = 12.5,
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
            Template = cbTpl,
            ItemContainerStyle = itemStyle
        };
        cb.SetResourceReference(Control.ForegroundProperty, "FgPrimary");
        for (int i = 0; i < items.Length; i++) cb.Items.Add(items[i]);
        if (items.Length > 0) cb.SelectedIndex = 0;
        return cb;
    }

    private static string GetComboRawValue(ComboBox cb)
    {
        if (cb == null || cb.SelectedItem == null) return "";
        ComboChoice cc = cb.SelectedItem as ComboChoice;
        return (cc != null) ? cc.RawValue : cb.SelectedItem.ToString();
    }

    private static void SelectComboValue(ComboBox cb, string val)
    {
        if (cb == null) return;
        for (int i = 0; i < cb.Items.Count; i++)
        {
            ComboChoice cc = cb.Items[i] as ComboChoice;
            string raw = (cc != null) ? cc.RawValue : cb.Items[i].ToString();
            if (string.Equals(raw, val, StringComparison.OrdinalIgnoreCase))
            {
                cb.SelectedIndex = i;
                return;
            }
        }
        if (cb.Items.Count > 0) cb.SelectedIndex = 0;
    }

    private void AddCheckRow(string label, bool ok, bool required)
    {
        StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        TextBlock tag = new TextBlock
        {
            Text = ok ? "[OK]" : (required ? "[MISSING]" : "[OPTIONAL]"),
            Width = 88,
            FontSize = 11.5,
            FontWeight = FontWeights.Bold
        };
        tag.SetResourceReference(TextBlock.ForegroundProperty, ok ? "OkGreen" : (required ? "ErrRed" : "WarnAmber"));
        TextBlock text = new TextBlock { Text = label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        row.Children.Add(tag);
        row.Children.Add(text);
        pnlChecks.Children.Add(row);
    }

    private UIElement MakeTitle(string title, string subtitle)
    {
        StackPanel sp = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        TextBlock t = new TextBlock { Text = title, FontSize = 23, FontWeight = FontWeights.Bold };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgPrimary");
        TextBlock s = new TextBlock { Text = subtitle, FontSize = 12.5, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
        s.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        sp.Children.Add(t);
        sp.Children.Add(s);
        return sp;
    }

    private TextBlock MakeSectionLabel(string text)
    {
        TextBlock t = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.Bold };
        t.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        return t;
    }

    private Border MakeCard(UIElement child)
    {
        Border b = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 15, 18, 15),
            Margin = new Thickness(0, 0, 0, 12),
            Child = child
        };
        b.SetResourceReference(Border.BackgroundProperty, "BgCard");
        b.SetResourceReference(Border.BorderBrushProperty, "BorderSub");
        return b;
    }

    private Button MakeButton(string text, string bgRes, string fgRes, double width, double height, double fontSize, bool bold)
    {
        ControlTemplate tpl = new ControlTemplate(typeof(Button));
        FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
        bd.Name = "BtnBorder";
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;

        bool isAccent = (bgRes == "Accent");
        Trigger hoverTrig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        if (isAccent)
        {
            hoverTrig.Setters.Add(new Setter(Border.BackgroundProperty, DynRes("AccentHov"), "BtnBorder"));
            hoverTrig.Setters.Add(new Setter(Border.BorderBrushProperty, DynRes("AccentHov"), "BtnBorder"));
        }
        else
        {
            hoverTrig.Setters.Add(new Setter(Border.BackgroundProperty, DynRes("BgHover"), "BtnBorder"));
            hoverTrig.Setters.Add(new Setter(Border.BorderBrushProperty, DynRes("BorderStrong"), "BtnBorder"));
        }
        tpl.Triggers.Add(hoverTrig);

        Trigger pressTrig = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        if (isAccent)
            pressTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85, "BtnBorder"));
        else
            pressTrig.Setters.Add(new Setter(Border.BackgroundProperty, DynRes("BgPressed"), "BtnBorder"));
        tpl.Triggers.Add(pressTrig);

        Trigger disTrig = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disTrig.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "BtnBorder"));
        tpl.Triggers.Add(disTrig);

        Button b = new Button
        {
            Content = text,
            BorderThickness = new Thickness(1),
            Height = height,
            FontSize = fontSize,
            FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
            Cursor = Cursors.Hand,
            FocusVisualStyle = null,
            Template = tpl
        };
        if (width > 0) b.Width = width;
        b.SetResourceReference(Control.BackgroundProperty, bgRes);
        b.SetResourceReference(Control.ForegroundProperty, fgRes);
        b.SetResourceReference(Control.BorderBrushProperty, isAccent ? "Accent" : "BorderSub");
        return b;
    }

    private static void SetStatusText(TextBlock tb, string text, string colorRes)
    {
        if (tb == null) return;
        tb.Text = text;
        tb.SetResourceReference(TextBlock.ForegroundProperty, colorRes);
    }

    private static bool IsInsideLarpSourceRepo(string path)
    {
        try
        {
            DirectoryInfo cur = new DirectoryInfo(System.IO.Path.GetFullPath(path));
            while (cur != null)
            {
                if (File.Exists(System.IO.Path.Combine(cur.FullName, ".larp-root")))
                    return true;
                cur = cur.Parent;
            }
        }
        catch { }
        return false;
    }

    private static string NormalizeDirPath(string path)
    {
        try { return System.IO.Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch { return (path ?? "").TrimEnd('\\', '/'); }
    }

    private static bool HasFiles(string dir, string pattern)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            foreach (string f in Directory.EnumerateFiles(dir, pattern))
                return true;
        }
        catch { }
        return false;
    }

    private void UpdateCacheLabels()
    {
        if (cachedCacheMb.HasValue)
        {
            long mb = cachedCacheMb.Value;
            if (lblPlayCache != null)
                lblPlayCache.Text = mb > 0 ? ("Warm (" + mb + " MB)") : "Cold (First boot compiles once)";
            if (lblSetupCacheSize != null)
                lblSetupCacheSize.Text = "Cache size: " + mb + " MB";
        }
        else
        {
            string cacheDir = System.IO.Path.Combine(baseDir, "cache");
            bool cold = !Directory.Exists(cacheDir) || !HasAnyFile(cacheDir);
            if (cold)
            {
                if (lblPlayCache != null) lblPlayCache.Text = "Cold (First boot compiles once)";
                if (lblSetupCacheSize != null) lblSetupCacheSize.Text = "Cache size: 0 MB";
            }
            else
            {
                if (lblPlayCache != null) lblPlayCache.Text = "Warm (measuring...)";
                if (lblSetupCacheSize != null) lblSetupCacheSize.Text = "Cache size: measuring...";
            }
        }
    }

    private void TriggerCacheSizeScan()
    {
        if (cacheScanRunning) return;
        string cacheDir = System.IO.Path.Combine(baseDir, "cache");
        if (!Directory.Exists(cacheDir) || !HasAnyFile(cacheDir))
        {
            cachedCacheMb = 0;
            UpdateCacheLabels();
            return;
        }
        cacheScanRunning = true;
        ThreadPool.QueueUserWorkItem(delegate
        {
            long mb = GetDirSizeMb(cacheDir);
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    cachedCacheMb = mb;
                    cacheScanRunning = false;
                    UpdateCacheLabels();
                }));
            }
            catch
            {
                cacheScanRunning = false;
            }
        });
    }

    private static bool HasAnyFile(string dir)
    {
        try
        {
            DirectoryInfo di = new DirectoryInfo(dir);
            foreach (FileInfo f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                return true;
        }
        catch { }
        return false;
    }

    private static long GetDirSizeMb(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        long bytes = 0;
        try
        {
            DirectoryInfo di = new DirectoryInfo(dir);
            foreach (FileInfo f in di.EnumerateFiles("*", SearchOption.AllDirectories))
                bytes += f.Length;
        }
        catch { }
        return bytes / (1024 * 1024);
    }

    private static DateTime GetLatestWriteTime(string dir)
    {
        DateTime latest = Directory.GetLastWriteTime(dir);
        try
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                DateTime ft = File.GetLastWriteTime(f);
                if (ft > latest) latest = ft;
            }
        }
        catch { }
        return latest;
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src))
            File.Copy(f, System.IO.Path.Combine(dst, System.IO.Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(src))
            CopyDir(d, System.IO.Path.Combine(dst, System.IO.Path.GetFileName(d)));
    }

    private static void EnablePerMonitorDpi()
    {
        try
        {
            if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
        }
        catch { }
        try { SetProcessDPIAware(); } catch { }
    }

    [STAThread]
    public static void Main()
    {
        EnablePerMonitorDpi();
        try
        {
            Application app = new Application();
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                MessageBox.Show("Unexpected UI error:\n" + e.Exception.Message, "SanLauncher Error", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            app.Run(new SanLauncherWindow());
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.ToString(), "SanLauncher Startup Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
