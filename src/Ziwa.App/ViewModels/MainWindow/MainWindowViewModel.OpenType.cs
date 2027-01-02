using CommunityToolkit.Mvvm.ComponentModel;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private (NodeId Id, string Family, int Weight)? _inspectedFace;
    public IReadOnlyList<OpenTypeFeatureOption> SelectedOpenTypeOptions { get; private set; } = [];
    public bool HasOpenTypeOptions => SelectedOpenTypeOptions.Count > 0;
    public bool CanEditOpenType => IsProjectEditable && HasEditableTextSelection &&
        SelectedNodes is [TextNode { HasRichStyleRuns: false }];

    private void SyncTextOpenType()
    {
        TextNode? text = SelectedNodes is [TextNode single] ? single : null;
        (NodeId, string, int)? face = text is null ? null : (text.Id, text.FontFamily, text.FontWeight);
        if (_inspectedFace != face)
        {
            _inspectedFace = face;
            SelectedOpenTypeOptions = text is null ? [] : SceneRenderer.GetSupportedOpenTypeFeatures(text.FontFamily, text.FontWeight)
                .Select(tag => new OpenTypeFeatureOption(tag, ChangeOpenType)).ToArray();
            OnPropertyChanged(nameof(SelectedOpenTypeOptions));
            OnPropertyChanged(nameof(HasOpenTypeOptions));
        }

        foreach (var option in SelectedOpenTypeOptions)
        {
            option.Sync(text!.OpenTypeFeatures);
        }

        OnPropertyChanged(nameof(CanEditOpenType));
    }

    private void ChangeOpenType(OpenTypeFeatureOption option, bool enabled)
    {
        if (CanEditOpenType && SelectedOpenTypeOptions.Contains(option))
        {
            EditSelectedText("تعديل خصائص الخط", $"OpenType.{option.Tag}",
                (doc, id) => FreeformSceneOperations.SetTextOpenTypeFeature(doc, id, option.Tag, enabled));
        }
    }
}

public sealed class OpenTypeFeatureOption(string tag, Action<OpenTypeFeatureOption, bool> change) : ObservableObject
{
    private bool _isChecked;
    public string Tag { get; } = tag;
    public string Label => Tag switch { "dlig" => "وصلات", "calt" => "بدائل", _ => Tag };
    public string Description => Tag switch
    {
        "dlig" => "وصلات اختيارية (dlig)",
        "calt" => "بدائل سياقية (calt)",
        _ => $"مجموعة أسلوبية ({Tag})",
    };

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (value != _isChecked)
            {
                change(this, value);
            }
        }
    }

    internal void Sync(OpenTypeFeatures features) => SetProperty(ref _isChecked, features.IsEnabled(Tag), nameof(IsChecked));
}
