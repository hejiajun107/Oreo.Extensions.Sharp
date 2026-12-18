using Oreo.Extensions;

namespace Oreo.UiHeadless;

/// <summary>
/// Fixed host-side theme of the Phase A reference host. In the real Oreo
/// integration these colours come from existing button looks / [VeraUI]
/// themes and are never sent by the extension; this deterministic table is
/// only a headless stand-in so hover/pressed/disabled rendering can be
/// asserted pixel by pixel.
/// </summary>
internal sealed record UiReferenceTheme
{
    public static UiReferenceTheme Default { get; } = new();

    public UiColor ViewportClear { get; init; } = new(18, 24, 34, 255);
    public UiColor PanelBackground { get; init; } = new(64, 64, 64, 255);
    public UiColor ButtonNormal { get; init; } = new(64, 64, 64, 255);
    public UiColor ButtonHover { get; init; } = new(96, 96, 96, 255);
    public UiColor ButtonPressed { get; init; } = new(32, 32, 32, 255);
    public UiColor ButtonDisabled { get; init; } = new(40, 40, 40, 255);
    public UiColor ButtonText { get; init; } = new(255, 255, 255, 255);
    public UiColor ButtonTextDisabled { get; init; } = new(140, 140, 140, 255);
    public UiColor TextColor { get; init; } = new(255, 255, 255, 255);
    public UiColor TextDisabled { get; init; } = new(140, 140, 140, 255);

    public UiColor ButtonBackground(UiState state) => state switch
    {
        UiState.Hover => ButtonHover,
        UiState.Pressed => ButtonPressed,
        UiState.Disabled => ButtonDisabled,
        _ => ButtonNormal,
    };

    public UiColor ButtonForeground(UiState state) =>
        state == UiState.Disabled ? ButtonTextDisabled : ButtonText;
}
