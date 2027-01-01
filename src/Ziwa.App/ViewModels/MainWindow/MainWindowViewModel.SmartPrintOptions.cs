using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.App.Services;
using Ziwa.Application.Printing;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedSmartBulkPreset))]
    private double _smartBulkWidthMm;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedSmartBulkPreset))]
    private double _smartBulkHeightMm;
    [ObservableProperty] private double _smartBulkCopies;
    [ObservableProperty] private string _smartRecipeName = string.Empty;
    [ObservableProperty] private SmartPrintRecipe? _selectedSmartRecipe;
    [ObservableProperty] private string _smartOptionsMessage = string.Empty;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SmartCostText))] private bool _smartCostEnabled;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SmartCostText))] private double _smartPaperCost;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SmartCostText))] private double _smartPrintCost;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SmartCostText))] private string _smartCostUnit = string.Empty;

    public IReadOnlyList<SmartPrintPreset> SmartBulkPresets { get; } = [new(35, 45), new(40, 60), new(100, 150)];
    public SmartPrintPreset? SelectedSmartBulkPreset
    {
        get => SmartBulkPresets.FirstOrDefault(p => p.WidthMm == SmartBulkWidthMm && p.HeightMm == SmartBulkHeightMm);
        set
        {
            if (value is not null && SmartBulkPresets.Contains(value))
            {
                SmartBulkWidthMm = value.WidthMm;
                SmartBulkHeightMm = value.HeightMm;
            }
        }
    }

    private IReadOnlyList<SmartPrintRecipe> _smartRecipes = [];
    public IReadOnlyList<SmartPrintRecipe> SmartRecipes
    {
        get => _smartRecipes;
        private set => SetProperty(ref _smartRecipes, value);
    }

    private SmartPrintPricing CurrentSmartPricing =>
        new(SmartCostEnabled, SmartPaperCost, SmartPrintCost, SmartCostUnit?.Trim() ?? string.Empty);

    public string SmartCostText
    {
        get
        {
            if (!SmartCostEnabled) { return string.Empty; }
            SmartPrintPricing pricing = CurrentSmartPricing;
            if (!pricing.IsValid) { return "تحقّق من تكاليف الورقة ووحدة السعر."; }
            if (SelectedSmartLayout is not { } layout) { return string.Empty; }

            decimal total = layout.Sheets.Length * ((decimal)pricing.PaperCost + (decimal)pricing.PrintCost);
            return $"التكلفة التقديرية: {total:0.00##} {pricing.Unit}";
        }
    }

    private void InitializeSmartOptions()
    {
        UserPreferences preferences = _preferences.Current;
        SelectedSmartBulkPreset = SmartBulkPresets[0];
        SmartBulkCopies = 1;
        SelectedSmartRecipe = null;
        SmartRecipeName = string.Empty;
        SmartRecipes = SmartPrintRecipe.Normalize(preferences.SmartRecipes);
        SmartOptionsMessage = string.Empty;

        SmartPrintPricing pricing = preferences.SmartPricing is { IsValid: true } saved ? saved : SmartPrintPricing.Default;
        SmartCostEnabled = pricing.Enabled;
        SmartPaperCost = pricing.PaperCost;
        SmartPrintCost = pricing.PrintCost;
        SmartCostUnit = pricing.Unit;
    }

    private void PersistSmartOptions()
    {
        SmartPrintPricing pricing = CurrentSmartPricing;
        if (!pricing.Enabled && !pricing.IsValid)
        {
            pricing = (_preferences.Current.SmartPricing ?? SmartPrintPricing.Default) with { Enabled = false };
        }
        if (pricing.IsValid && pricing != (_preferences.Current.SmartPricing ?? SmartPrintPricing.Default))
        {
            _preferences.Update(p => p with { SmartPricing = pricing });
        }
    }

    partial void OnSelectedSmartRecipeChanged(SmartPrintRecipe? value)
    {
        if (value is not null)
        {
            SmartRecipeName = value.Name;
            SmartOptionsMessage = string.Empty;
        }
    }

    [RelayCommand]
    private void SaveSmartRecipe()
    {
        if (!IsSmartPrintOpen) { return; }
        string name = SmartRecipeName?.Trim() ?? string.Empty;
        if (!SmartPrintRecipe.ValidLabel(name, SmartPrintRecipe.MaxNameLength))
        {
            SmartOptionsMessage = $"أدخل اسمًا صالحًا حتى {SmartPrintRecipe.MaxNameLength} حرفًا.";
            return;
        }
        var recipe = new SmartPrintRecipe(name, SmartSettings(), SmartBulkWidthMm, SmartBulkHeightMm, SmartBulkCopies);
        if (!recipe.IsValid)
        {
            SmartOptionsMessage = "تحقّق من المقاس والنسخ والهامش والفاصل.";
            return;
        }

        var recipes = SmartRecipes.ToList();
        int index = recipes.FindIndex(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (recipes[index] != SelectedSmartRecipe)
            {
                SmartOptionsMessage = "الاسم مستخدم. اختر الوصفة أولًا لتحديثها.";
                return;
            }
            recipes[index] = recipe;
        }
        else if (recipes.Count < SmartPrintRecipe.MaxRecipes)
        {
            recipes.Add(recipe);
        }
        else
        {
            SmartOptionsMessage = $"الحد الأقصى {SmartPrintRecipe.MaxRecipes} وصفة.";
            return;
        }
        SaveSmartRecipes(recipes, name, index >= 0 ? "حُدّثت الوصفة." : "حُفظت الوصفة.");
    }

    [RelayCommand]
    private void DeleteSmartRecipe()
    {
        if (!IsSmartPrintOpen) { return; }
        if (SelectedSmartRecipe is not { } recipe || !SmartRecipes.Contains(recipe) ||
            !string.Equals(recipe.Name, SmartRecipeName?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            SmartOptionsMessage = "اختر الوصفة المراد حذفها.";
            return;
        }
        SaveSmartRecipes(SmartRecipes.Where(r => r != recipe).ToArray(), string.Empty, "حُذفت الوصفة.");
    }

    private void SaveSmartRecipes(IReadOnlyList<SmartPrintRecipe> recipes, string name, string message)
    {
        // Never overwrite a newer list from another open window.
        bool changed = false;
        _preferences.Update(p =>
        {
            if (!SmartPrintRecipe.Normalize(p.SmartRecipes).SequenceEqual(SmartRecipes)) { return p; }
            changed = true;
            return p with { SmartRecipes = recipes };
        });
        SelectedSmartRecipe = null;
        SmartRecipes = SmartPrintRecipe.Normalize(_preferences.Current.SmartRecipes);
        SmartRecipeName = name;
        SmartOptionsMessage = changed ? message : "تغيّرت الوصفات. اختر الوصفة مجددًا.";
    }

    [RelayCommand]
    private void LoadSmartRecipe()
    {
        if (!IsSmartPrintOpen) { return; }
        if (SelectedSmartRecipe is not { IsValid: true } recipe || !SmartRecipes.Contains(recipe))
        {
            SmartOptionsMessage = "اختر وصفة لتحميلها.";
            return;
        }
        ApplySmartBulk(recipe.WidthMm, recipe.HeightMm, recipe.Copies, recipe);
    }

    [RelayCommand]
    private void SmartBulkApply() => ApplySmartBulk(SmartBulkWidthMm, SmartBulkHeightMm, SmartBulkCopies, null);

    private void ApplySmartBulk(double width, double height, double copies, SmartPrintRecipe? recipe)
    {
        if (!IsSmartPrintOpen || _changingSmartRows || !SmartSourceIsCurrent) { return; }
        if (!SmartPrintRecipe.ValidOrder(width, height, copies))
        {
            SmartOptionsMessage = $"تحقّق من المقاس وعدد النسخ الصحيح بين 1 و{SmartPrintPlanner.MaxCopies}.";
            return;
        }

        var targets = new List<SmartPrintRow>();
        double total = 0;
        foreach (SmartPrintRow row in SmartPrintRows.Where(r => r.Included))
        {
            bool editable = !row.Pinned && !row.Source.IsLocked;
            double quantity = editable ? copies : row.Copies;
            total += quantity;
            if (!SmartPrintRecipe.ValidCopies(quantity) || total > SmartPrintPlanner.MaxCopies)
            {
                SmartOptionsMessage = $"تحقّق من النسخ. الحد الإجمالي {SmartPrintPlanner.MaxCopies} نسخة.";
                return;
            }
            if (editable) { targets.Add(row); }
        }
        if (targets.Count == 0)
        {
            SmartOptionsMessage = "لا توجد صور مشمولة قابلة للتعديل.";
            return;
        }

        // Validate the whole batch before publishing settings or touching any row.
        _changingSmartRows = true;
        try
        {
            if (recipe is not null)
            {
                SmartRecipeName = recipe.Name;
                SmartMarginMm = recipe.Settings.MarginMm;
                SmartGapMm = recipe.Settings.GapMm;
                SmartAllowRotation = recipe.Settings.AllowRotation;
                SmartTrimMarks = recipe.Settings.TrimMarks;
                SmartBulkWidthMm = width;
                SmartBulkHeightMm = height;
                SmartBulkCopies = copies;
            }
            var size = new SmartPrintPreset(width, height);
            foreach (SmartPrintRow row in targets)
            {
                row.SelectedPreset = size;
                row.Copies = copies;
            }
        }
        finally { _changingSmartRows = false; }
        SmartOptionsMessage = $"عُدّلت الصور: {targets.Count}";
        QueueSmartPlan();
    }
}
