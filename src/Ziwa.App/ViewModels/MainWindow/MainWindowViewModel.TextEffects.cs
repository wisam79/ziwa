using Avalonia.Media;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private TextEffectSpec _inspectedTextEffects = TextEffectSpec.None;

    public bool HasEditableTextSelection => SelectedNodes is [TextNode { IsLocked: false, IsVisible: true }];

    // Read from the inspector snapshot, but always edit the current node through EditTextEffect.
    private void SyncTextEffectDetails()
    {
        OnPropertyChanged(nameof(HasEditableTextSelection));
        TextEffectSpec effects = SelectedNodes is [TextNode text] ? text.EffectiveEffects : TextEffectSpec.None;
        if (effects == _inspectedTextEffects)
        {
            return;
        }

        _inspectedTextEffects = effects;
        OnPropertyChanged(nameof(SelectedTextPillPaddingMm));
        OnPropertyChanged(nameof(SelectedTextPillCornerRadiusMm));
        OnPropertyChanged(nameof(SelectedTextShadowColor));
        OnPropertyChanged(nameof(SelectedTextShadowOffsetXMm));
        OnPropertyChanged(nameof(SelectedTextShadowOffsetYMm));
        OnPropertyChanged(nameof(SelectedTextShadowBlurRadiusMm));
    }

    public double SelectedTextPillPaddingMm
    {
        get => _inspectedTextEffects.PillPaddingMm;
        set => EditPillDimension("تغيير حشوة خلفية النص", nameof(SelectedTextPillPaddingMm), value,
            fx => fx with { PillPaddingMm = value });
    }

    public double SelectedTextPillCornerRadiusMm
    {
        get => _inspectedTextEffects.PillCornerRadiusMm;
        set => EditPillDimension("تغيير استدارة خلفية النص", nameof(SelectedTextPillCornerRadiusMm), value,
            fx => fx with { PillCornerRadiusMm = value });
    }

    private void EditPillDimension(string description, string property, double value, Func<TextEffectSpec, TextEffectSpec> change)
    {
        if (SelectedTextHasPill && !HasSelectedTextCurve && double.IsFinite(value) && value >= 0)
        {
            EditTextEffect(description, property, fx => fx.PillBackgroundColor is null ? fx : change(fx));
        }
    }

    public Color SelectedTextShadowColor
    {
        get => _inspectedTextEffects.Shadow is { } shadow ? ToAvaloniaColor(shadow.Color) : Colors.Transparent;
        set => EditShadowDetail("تغيير لون ظل النص", nameof(SelectedTextShadowColor),
            shadow => shadow with { Color = ToColorRgba(value) });
    }

    public double SelectedTextShadowOffsetXMm
    {
        get => _inspectedTextEffects.Shadow?.OffsetXMm ?? 0;
        set
        {
            if (double.IsFinite(value))
            {
                EditShadowDetail("إزاحة ظل النص أفقياً", nameof(SelectedTextShadowOffsetXMm),
                    shadow => shadow with { OffsetXMm = value });
            }
        }
    }

    public double SelectedTextShadowOffsetYMm
    {
        get => _inspectedTextEffects.Shadow?.OffsetYMm ?? 0;
        set
        {
            if (double.IsFinite(value))
            {
                EditShadowDetail("إزاحة ظل النص رأسياً", nameof(SelectedTextShadowOffsetYMm),
                    shadow => shadow with { OffsetYMm = value });
            }
        }
    }

    public double SelectedTextShadowBlurRadiusMm
    {
        get => _inspectedTextEffects.Shadow?.BlurRadiusMm ?? 0;
        set
        {
            if (double.IsFinite(value) && value >= 0)
            {
                EditShadowDetail("تغيير تمويه ظل النص", nameof(SelectedTextShadowBlurRadiusMm),
                    shadow => shadow with { BlurRadiusMm = value });
            }
        }
    }

    private void EditShadowDetail(string description, string property, Func<ShadowSpec, ShadowSpec> change)
    {
        if (SelectedTextHasShadow)
        {
            EditTextEffect(description, property, fx => fx.Shadow is { } shadow
                ? fx with { Shadow = change(shadow) }
                : fx);
        }
    }
}
