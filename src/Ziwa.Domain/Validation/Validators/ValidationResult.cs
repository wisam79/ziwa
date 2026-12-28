using System.Collections.Immutable;

namespace Ziwa.Domain.Validation;

public sealed record ValidationResult(bool IsValid, ImmutableArray<string> Errors);
