using Ziwa.Application.Printing;
using Ziwa.Domain.PrePress;

namespace Ziwa.App.ViewModels;

public sealed record ExportDpiOption(double Dpi, string TitleAr);

public sealed record PrintOrientationOption(PrintOrientationKind Kind, string TitleAr);

public sealed record CmykProfileOption(CmykProfileKind Kind, string TitleAr);

public sealed record PrintScaleModeOption(PrintScaleMode Mode, string TitleAr);
