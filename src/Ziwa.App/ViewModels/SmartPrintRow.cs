using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
using Ziwa.Domain.Models;

namespace Ziwa.App.ViewModels;

public sealed record SmartPrintPreset(double WidthMm, double HeightMm, bool IsOriginal = false)
{
    public string Label => IsOriginal ? "الأصلي" : $"{WidthMm}×{HeightMm}";
}

public sealed partial class SmartPrintRow(ImageNode source, bool included) : ObservableObject
{
    public ImageNode Source { get; } = source;
    public bool IsSelectedSource { get; init; }
    public bool IsImported { get; init; }

    private SKBitmap? _thumbnail;
    public SKBitmap? Thumbnail
    {
        get => _thumbnail;
        internal set => SetProperty(ref _thumbnail, value);
    }

    [ObservableProperty]
    private bool _included = included;

    [ObservableProperty]
    private double _copies = 1;

    private bool _pinned = source.IsLocked;
    private double _widthMm = source.BoundsMm.Width;
    private double _heightMm = source.BoundsMm.Height;

    public bool Pinned
    {
        get => !IsImported && _pinned;
        set
        {
            if (IsImported || Source.IsLocked || value == _pinned)
                return;

            _pinned = value;
            if (value)
                SetSize(Source.BoundsMm.Width, Source.BoundsMm.Height);
            OnPropertyChanged();
        }
    }

    public double WidthMm
    {
        get => _widthMm;
        set
        {
            if (!Pinned)
                SetSize(value, HeightMm);
        }
    }

    public double HeightMm
    {
        get => _heightMm;
        set
        {
            if (!Pinned)
                SetSize(WidthMm, value);
        }
    }

    public IReadOnlyList<SmartPrintPreset> Presets { get; } =
    [
        new(source.BoundsMm.Width, source.BoundsMm.Height, IsOriginal: true),
        new(35, 45),
        new(40, 60),
        new(100, 150)
    ];

    public SmartPrintPreset? SelectedPreset
    {
        get => Presets.FirstOrDefault(p => p.WidthMm == WidthMm && p.HeightMm == HeightMm);
        set
        {
            if (!Pinned && value is not null)
                SetSize(value.WidthMm, value.HeightMm);
        }
    }

    private void SetSize(double width, double height)
    {
        bool widthChanged = width != _widthMm;
        bool heightChanged = height != _heightMm;
        if (!widthChanged && !heightChanged)
            return;

        // Publish both dimensions together so replanning never sees a partial preset.
        (_widthMm, _heightMm) = (width, height);
        if (widthChanged)
            OnPropertyChanged(nameof(WidthMm));
        if (heightChanged)
            OnPropertyChanged(nameof(HeightMm));
        OnPropertyChanged(nameof(SelectedPreset));
    }
}
