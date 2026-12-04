using Godot;
using System.Collections.Generic;

namespace Extraction;

/// Dirección visual (atardecer sucio, niebla) y presets de calidad.
/// La calidad se guarda en user://graficos.cfg.  F2: cambiar calidad   F3: contador de FPS.
/// Argumentos de prueba: --quality=bajo|medio|alto|ultra  --fps  --no-vsync
public partial class Graphics : Node
{
    public enum Quality { Bajo, Medio, Alto, Ultra }
    public static Graphics I { get; private set; }
    public Quality Current { get; private set; } = Quality.Alto;

    /// Antialiasing. Automático = lo que trae el preset (sin TAA salvo que se elija).
    public enum AntiAlias { Automatico, Msaa4Smaa, Msaa8Smaa, Smaa, Taa, Fxaa, Ninguno }
    public AntiAlias Aa { get; private set; } = AntiAlias.Automatico;

    const string ConfigPath = "user://graficos.cfg";
    Godot.Environment _env;
    DirectionalLight3D _sun;
    CanvasLayer _overlay;
    Label _fps;
    double _fpsAcc; int _fpsFrames; double _worstMs;

    public override void _EnterTree() => I = this;

    /// Giro del HDRI para que su sol coincida con la luz direccional.
    public static float SkyYaw = 0;
    /// Cielo elegido (archivo en cielo/). --cielo=NOMBRE para probar otros.
    public static string SkyName = "qwantani_sunset_puresky";
    /// Dirección horizontal del sol en los HDRI (los dos tienen el sol en u≈0,6 del panorama).
    public static float SunYaw = 35;

    public override void _Ready()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(ConfigPath) == Error.Ok)
        {
            Current = (Quality)(int)cfg.GetValue("video", "calidad", (int)Quality.Alto);
            Aa = (AntiAlias)(int)cfg.GetValue("video", "antialias", 0);
        }
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--quality="))
                Current = arg["--quality=".Length..].ToLower() switch
                {
                    "bajo" => Quality.Bajo, "medio" => Quality.Medio, "ultra" => Quality.Ultra, _ => Quality.Alto,
                };
            else if (arg == "--fps") ShowFps(true);
            else if (arg.StartsWith("--aa=")) Aa = (AntiAlias)arg["--aa=".Length..].ToInt();
            else if (arg.StartsWith("--cielo=")) SkyName = arg["--cielo=".Length..];
            else if (arg.StartsWith("--sol=")) SunYaw = arg["--sol=".Length..].ToFloat();
            else if (arg == "--no-vsync") DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);

        _overlay = new CanvasLayer { Layer = 100 };
        _fps = new Label { Position = new Vector2(8, 4), Visible = _fpsVisible };
        _fps.AddThemeFontSizeOverride("font_size", 14);
        _fps.AddThemeColorOverride("font_outline_color", Colors.Black);
        _fps.AddThemeConstantOverride("outline_size", 4);
        _overlay.AddChild(_fps);
        AddChild(_overlay);
    }

    bool _fpsVisible;
    void ShowFps(bool on) { _fpsVisible = on; if (_fps != null) _fps.Visible = on; }

    // ---------- escena ----------

    /// Cielo, sol, niebla y color. Lo llama Main al armar el mapa.
    public void BuildWorld(Node parent)
    {
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.32f, 0.38f, 0.46f),
            SkyHorizonColor = new Color(0.86f, 0.62f, 0.42f),
            GroundHorizonColor = new Color(0.5f, 0.4f, 0.32f),
            GroundBottomColor = new Color(0.16f, 0.14f, 0.12f),
            SunAngleMax = 20f,
            SunCurve = 0.08f,
        };
        // Cielo HDRI (Poly Haven, CC0) si está; si no, el procedural.
        Material skyMat = sky;
        string Hdri = $"res://cielo/{SkyName}.hdr";
        if (ResourceLoader.Exists(Hdri))
            skyMat = new PanoramaSkyMaterial { Panorama = GD.Load<Texture2D>(Hdri), EnergyMultiplier = 0.85f };
        _env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = skyMat, RadianceSize = Sky.RadianceSizeEnum.Size256 },
            SkyRotation = new Vector3(0, Mathf.DegToRad(SkyYaw), 0),
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.7f,
            AmbientLightEnergy = 0.55f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 0.95f,
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Exponential,
            FogLightColor = new Color(0.6f, 0.52f, 0.42f),
            FogDensity = 0.0035f,
            FogSunScatter = 0.25f,
            FogSkyAffect = 0.35f,
            FogAerialPerspective = 0.3f,
            VolumetricFogDensity = 0.008f,
            VolumetricFogAlbedo = new Color(0.85f, 0.78f, 0.68f),
            VolumetricFogAnisotropy = 0.6f,
            VolumetricFogLength = 80f,
            // Sin reproyección temporal: deja estelas como el TAA al moverse.
            VolumetricFogTemporalReprojectionEnabled = false,
            VolumetricFogSkyAffect = 0.2f,
            GlowIntensity = 0.5f,
            GlowBloom = 0.05f,
            GlowHdrThreshold = 1.1f,
            AdjustmentEnabled = true,
            AdjustmentContrast = 1.16f,
            AdjustmentSaturation = 0.85f,
            AdjustmentBrightness = 0.98f,
            SsaoRadius = 1.2f,
            SsaoIntensity = 2.2f,
            SsilIntensity = 0.8f,
        };
        parent.AddChild(new WorldEnvironment { Environment = _env });

        // Sol bajo de atardecer, cálido.
        _sun = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-14, SunYaw, 0),
            LightColor = new Color(1f, 0.74f, 0.5f),
            LightEnergy = 2.0f,
            ShadowEnabled = true,
            ShadowBlur = 1.2f,
            DirectionalShadowMaxDistance = 90f,
            LightVolumetricFogEnergy = 1.5f,
        };
        parent.AddChild(_sun);
        Apply(Current, save: false);
    }

    // ---------- calidad ----------

    public void Apply(Quality q, bool save = true)
    {
        Current = q;
        var vp = GetViewport();
        int i = (int)q;
        // Antialiasing efectivo: el elegido, o el del preset.
        var aa = Aa != AntiAlias.Automatico ? Aa : q switch
        {
            Quality.Bajo => AntiAlias.Fxaa,
            Quality.Medio => AntiAlias.Smaa,
            _ => AntiAlias.Msaa4Smaa,
        };
        // Reescalado en Bajo/Medio (renderiza al 59 % / 77 %). FSR 2 es temporal: solo se usa con TAA;
        // con cualquier otro antialiasing se reescala con FSR 1, que no deja estelas.
        bool upscale = q <= Quality.Medio;
        vp.Scaling3DMode = !upscale ? Viewport.Scaling3DModeEnum.Bilinear
            : aa == AntiAlias.Taa ? Viewport.Scaling3DModeEnum.Fsr2 : Viewport.Scaling3DModeEnum.Fsr;
        vp.Scaling3DScale = q switch { Quality.Bajo => 0.59f, Quality.Medio => 0.77f, _ => 1f };
        vp.UseTaa = aa == AntiAlias.Taa && !upscale;
        vp.Msaa3D = upscale ? Viewport.Msaa.Disabled : aa switch
        {
            AntiAlias.Msaa4Smaa => Viewport.Msaa.Msaa4X,
            AntiAlias.Msaa8Smaa => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
        vp.ScreenSpaceAA = aa switch
        {
            AntiAlias.Fxaa => Viewport.ScreenSpaceAAEnum.Fxaa,
            AntiAlias.Smaa or AntiAlias.Msaa4Smaa or AntiAlias.Msaa8Smaa => Viewport.ScreenSpaceAAEnum.Smaa,
            _ => Viewport.ScreenSpaceAAEnum.Disabled,
        };
        // Sin TAA el brillo especular titila; el limitador de rugosidad lo calma.
        RenderingServer.ScreenSpaceRoughnessLimiterSetActive(aa != AntiAlias.Taa, 0.25f, 0.18f);
        vp.UseDebanding = q >= Quality.Alto;

        RenderingServer.DirectionalShadowAtlasSetSize(new[] { 1024, 2048, 4096, 4096 }[i], true);
        RenderingServer.DirectionalSoftShadowFilterSetQuality(
            new[] { RenderingServer.ShadowQuality.Hard, RenderingServer.ShadowQuality.SoftLow,
                    RenderingServer.ShadowQuality.SoftMedium, RenderingServer.ShadowQuality.SoftHigh }[i]);
        RenderingServer.EnvironmentSetSsaoQuality(
            q == Quality.Ultra ? RenderingServer.EnvironmentSsaoQuality.High : RenderingServer.EnvironmentSsaoQuality.Medium,
            true, 0.5f, 2, 50, 300);
        RenderingServer.EnvironmentSetVolumetricFogVolumeSize(q == Quality.Ultra ? 128 : 64, q == Quality.Ultra ? 96 : 48);
        RenderingServer.EnvironmentSetSdfgiRayCount(RenderingServer.EnvironmentSdfgiRayCount.Count32);

        if (_sun != null)
        {
            _sun.DirectionalShadowMode = q == Quality.Bajo
                ? DirectionalLight3D.ShadowMode.Parallel2Splits : DirectionalLight3D.ShadowMode.Parallel4Splits;
            _sun.DirectionalShadowMaxDistance = new[] { 45f, 70f, 90f, 120f }[i];
        }
        if (_env != null)
        {
            _env.SsaoEnabled = q >= Quality.Medio;
            _env.SsilEnabled = q >= Quality.Alto;
            _env.SsrEnabled = q >= Quality.Alto;   // reflejos en el agua del canal
            _env.VolumetricFogEnabled = q >= Quality.Medio;
            _env.GlowEnabled = q >= Quality.Medio;
            _env.SdfgiEnabled = q == Quality.Ultra;
            // Sin niebla volumétrica la exponencial hace todo el trabajo.
            _env.FogDensity = q == Quality.Bajo ? 0.007f : 0.0035f;
        }
        if (save)
        {
            var cfg = new ConfigFile();
            cfg.SetValue("video", "calidad", i);
            cfg.SetValue("video", "antialias", (int)Aa);
            cfg.Save(ConfigPath);
        }
        GD.Print("[graficos] calidad ", q);
    }

    public void SetAntiAlias(AntiAlias aa) { Aa = aa; Apply(Current); }

    public static string Name(AntiAlias a) => a switch
    {
        AntiAlias.Automatico => "Automático (según calidad)",
        AntiAlias.Msaa4Smaa => "MSAA 4x + SMAA",
        AntiAlias.Msaa8Smaa => "MSAA 8x + SMAA",
        AntiAlias.Smaa => "SMAA",
        AntiAlias.Taa => "TAA",
        AntiAlias.Fxaa => "FXAA",
        _ => "Ninguno",
    };

    public static string Name(Quality q) => q switch
    {
        Quality.Bajo => "Bajo", Quality.Medio => "Medio", Quality.Alto => "Alto", _ => "Ultra",
    };

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (k.PhysicalKeycode == Key.F3) ShowFps(!_fpsVisible);
        else if (k.PhysicalKeycode == Key.F2) Apply((Quality)(((int)Current + 1) % 4));
    }

    public override void _Process(double delta)
    {
        if (!_fpsVisible) return;
        _fpsAcc += delta; _fpsFrames++;
        _worstMs = System.Math.Max(_worstMs, delta * 1000);
        if (_fpsAcc < 0.5) return;
        _fps.Text = $"{_fpsFrames / _fpsAcc:0} FPS   {_fpsAcc * 1000 / _fpsFrames:0.0} ms (peor {_worstMs:0.0})   {Name(Current)} · {Name(EffectiveAaShort())} · F2";
        _fpsAcc = 0; _fpsFrames = 0; _worstMs = 0;
    }

    AntiAlias EffectiveAaShort() => Aa != AntiAlias.Automatico ? Aa
        : Current switch { Quality.Bajo => AntiAlias.Fxaa, Quality.Medio => AntiAlias.Smaa, _ => AntiAlias.Msaa4Smaa };

    // ---------- materiales ----------
    // Triplanar con ruido: manchas de mugre, rugosidad variable y relieve. Sin texturas
    // externas todavía; los mismos materiales se cambian por texturas de verdad después.

    static readonly Dictionary<string, StandardMaterial3D> Cache = new();

    public enum Surface { Ground, Concrete, Wood, Metal }

    /// Material PBR de texturas/ (ambientCG, CC0). metros: tamaño de un mosaico de la textura.
    public static StandardMaterial3D Tex(string id, float meters = 2f, Color? tint = null, bool triplanar = true)
    {
        string key = $"tex:{id}:{meters}:{tint?.ToHtml()}:{triplanar}";
        if (Cache.TryGetValue(key, out var m)) return m;
        string b = $"res://texturas/{id}/{id}_1K-JPG_";
        m = new StandardMaterial3D
        {
            AlbedoTexture = GD.Load<Texture2D>(b + "Color.jpg"),
            AlbedoColor = tint ?? Colors.White,
            NormalEnabled = true,
            NormalTexture = GD.Load<Texture2D>(b + "NormalGL.jpg"),
            RoughnessTexture = GD.Load<Texture2D>(b + "Roughness.jpg"),
            RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Grayscale,
            Roughness = 1,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        if (ResourceLoader.Exists(b + "AmbientOcclusion.jpg"))
        {
            m.AOEnabled = true;
            m.AOTexture = GD.Load<Texture2D>(b + "AmbientOcclusion.jpg");
            m.AOTextureChannel = BaseMaterial3D.TextureChannel.Grayscale;
        }
        if (triplanar)
        {
            m.Uv1Triplanar = true;
            m.Uv1WorldTriplanar = true;
            m.Uv1Scale = Vector3.One / meters;
            m.Uv1TriplanarSharpness = 4f;
        }
        Cache[key] = m;
        return m;
    }

    public static StandardMaterial3D Material(Surface s, Color tint)
    {
        string key = $"{s}{tint.ToHtml()}";
        if (Cache.TryGetValue(key, out var m)) return m;
        var (freq, grime, scale, bump) = s switch
        {
            Surface.Ground => (0.012f, 0.4f, 0.12f, 0.5f),
            Surface.Concrete => (0.02f, 0.32f, 0.15f, 0.3f),
            Surface.Wood => (0.03f, 0.3f, 0.3f, 0.4f),
            _ => (0.035f, 0.35f, 0.25f, 0.2f),
        };
        var grad = new Gradient();
        grad.SetColor(0, new Color(1 - grime, 1 - grime * 1.05f, 1 - grime * 1.15f));
        grad.SetColor(1, new Color(1.05f, 1.03f, 1f));
        grad.AddPoint(0.55f, new Color(0.92f, 0.9f, 0.86f));
        var albedo = new NoiseTexture2D
        {
            Width = 512, Height = 512, Seamless = true, GenerateMipmaps = true, ColorRamp = grad,
            Noise = new FastNoiseLite { Frequency = freq, FractalOctaves = 5, Seed = (int)s * 17 },
        };
        var normal = new NoiseTexture2D
        {
            Width = 512, Height = 512, Seamless = true, AsNormalMap = true, BumpStrength = 6f, GenerateMipmaps = true,
            Noise = new FastNoiseLite { Frequency = freq * 6, FractalOctaves = 3, Seed = (int)s * 31 + 5 },
        };
        m = new StandardMaterial3D
        {
            AlbedoColor = tint,
            AlbedoTexture = albedo,
            Roughness = s == Surface.Metal ? 0.6f : 0.92f,
            Metallic = s == Surface.Metal ? 0.5f : 0f,
            RoughnessTexture = albedo,
            RoughnessTextureChannel = BaseMaterial3D.TextureChannel.Red,
            NormalEnabled = true,
            NormalTexture = normal,
            NormalScale = bump,
            Uv1Triplanar = true,
            Uv1WorldTriplanar = true,
            Uv1Scale = new Vector3(scale, scale, scale),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        Cache[key] = m;
        return m;
    }
}
