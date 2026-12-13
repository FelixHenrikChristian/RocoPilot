using RocoPilot.Configuration;
using RocoPilot.Models.Capture;
using RocoPilot.Models.TextRecognition;

namespace RocoPilot.Models.Runtime;

public sealed class RuntimeTaskStartOptions
{
    public CaptureMethod CaptureMethod
    {
        get;
        init;
    }

    public TextRecognitionMethod TextRecognitionMethod => TextRecognitionDefaults.Method;

    public bool RecognitionOverlayEnabled
    {
        get;
        set;
    }

    public bool InfoOverlayEnabled
    {
        get;
        set;
    }

    public bool InfoOverlayLocked
    {
        get;
        set;
    }

    public bool InfoOverlayEncounterPanelEnabled
    {
        get;
        internal set;
    } = true;

    public int InfoOverlayOpacityPercent
    {
        get;
        internal set;
    } = Overlay.InfoOverlayAppearance.DefaultOpacityPercent;

    public Overlay.InfoOverlayMaterial InfoOverlayMaterial
    {
        get;
        internal set;
    } = Overlay.InfoOverlayAppearance.DefaultMaterial;

    public int InfoOverlayLiquidGlassTintPercent
    {
        get;
        internal set;
    } = Overlay.InfoOverlayAppearance.DefaultLiquidGlassTintPercent;

    public double InfoOverlayLiquidGlassBlurPx
    {
        get;
        internal set;
    } = Overlay.InfoOverlayAppearance.DefaultLiquidGlassBlurPx;

    public bool EncounterStatisticsEnabled
    {
        get;
        init;
    }

    public AutoBattleSettings AutoBattleSettings
    {
        get;
        init;
    } = AutoBattleSettings.CreateDefault();
}
