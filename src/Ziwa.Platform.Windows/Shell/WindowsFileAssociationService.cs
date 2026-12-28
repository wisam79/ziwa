using System.Runtime.Versioning;
using Microsoft.Win32;
using Ziwa.Application.Abstractions;

namespace Ziwa.Platform.Windows.Shell;

[SupportedOSPlatform("windows")]
public sealed class WindowsFileAssociationService : IFileAssociationService
{
    private const string ProgId = "ZiwaStudio.Project";
    private const string ExtensionKeyName = ".ziwa";
    private const string FriendlyTypeLabel = "مشروع Ziwa Studio";
    private const string FriendlyAppLabel = "Ziwa Studio";
    private const string ContentType = "application/vnd.ziwa.project";

    private readonly string _classesSubKeyPrefix;
    private readonly string? _executablePath;

    public WindowsFileAssociationService(string? classesSubKeyPrefix = null, string? executablePath = null)
    {
        _classesSubKeyPrefix = string.IsNullOrWhiteSpace(classesSubKeyPrefix)
            ? @"Software\Classes"
            : classesSubKeyPrefix.Trim().Trim('\\');
        _executablePath = string.IsNullOrWhiteSpace(executablePath)
            ? Environment.ProcessPath
            : executablePath.Trim();
    }

    public bool IsZiwaExtensionRegistered()
    {
        try
        {
            using RegistryKey? extKey = Registry.CurrentUser.OpenSubKey($@"{_classesSubKeyPrefix}\{ExtensionKeyName}");
            if (!string.Equals(extKey?.GetValue(null) as string, ProgId, StringComparison.Ordinal))
            {
                return false;
            }

            using RegistryKey? cmdKey = Registry.CurrentUser.OpenSubKey($@"{_classesSubKeyPrefix}\{ProgId}\shell\open\command");
            string? cmd = cmdKey?.GetValue(null) as string;
            return !string.IsNullOrWhiteSpace(cmd) &&
                   cmd.Contains("\"%1\"", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public string ResolveDocumentIconSpec()
    {
        if (string.IsNullOrWhiteSpace(_executablePath))
        {
            return string.Empty;
        }

        string? exeDir = Path.GetDirectoryName(_executablePath);
        if (!string.IsNullOrWhiteSpace(exeDir))
        {
            string projectIconPath = Path.Combine(exeDir, "Assets", "Icons", "ziwa-project.ico");
            if (File.Exists(projectIconPath))
            {
                return $"\"{projectIconPath}\"";
            }
        }

        return $"\"{_executablePath}\",0";
    }

    public void EnsureZiwaExtensionRegistered()
    {
        if (string.IsNullOrWhiteSpace(_executablePath))
        {
            return;
        }

        string commandSpec = $"\"{_executablePath}\" \"%1\"";
        string iconSpec = ResolveDocumentIconSpec();
        string exeFileName = Path.GetFileName(_executablePath);
        bool changed = false;

        using (RegistryKey extKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\{ExtensionKeyName}"))
        {
            changed |= SetValueIfDifferent(extKey, null, ProgId);
            changed |= SetValueIfDifferent(extKey, "Content Type", ContentType);
            changed |= SetValueIfDifferent(extKey, "PerceivedType", "document");
        }

        using (RegistryKey openWithKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\{ExtensionKeyName}\OpenWithProgids"))
        {
            changed |= SetValueIfDifferent(openWithKey, ProgId, string.Empty);
        }

        using (RegistryKey progKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\{ProgId}"))
        {
            changed |= SetValueIfDifferent(progKey, null, FriendlyTypeLabel);
            changed |= SetValueIfDifferent(progKey, "FriendlyTypeName", FriendlyTypeLabel);
        }

        using (RegistryKey iconKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\{ProgId}\DefaultIcon"))
        {
            changed |= SetValueIfDifferent(iconKey, null, iconSpec);
        }

        using (RegistryKey openKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\{ProgId}\shell\open"))
        {
            changed |= SetValueIfDifferent(openKey, "FriendlyAppName", FriendlyAppLabel);
        }

        using (RegistryKey cmdKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\{ProgId}\shell\open\command"))
        {
            changed |= SetValueIfDifferent(cmdKey, null, commandSpec);
        }

        if (!string.IsNullOrWhiteSpace(exeFileName))
        {
            using (RegistryKey appKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\Applications\{exeFileName}"))
            {
                changed |= SetValueIfDifferent(appKey, "FriendlyAppName", FriendlyAppLabel);
            }

            using (RegistryKey supportedKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\Applications\{exeFileName}\SupportedTypes"))
            {
                changed |= SetValueIfDifferent(supportedKey, ExtensionKeyName, string.Empty);
            }

            using (RegistryKey appCmdKey = Registry.CurrentUser.CreateSubKey($@"{_classesSubKeyPrefix}\Applications\{exeFileName}\shell\open\command"))
            {
                changed |= SetValueIfDifferent(appCmdKey, null, commandSpec);
            }
        }

        if (changed && string.Equals(_classesSubKeyPrefix, @"Software\Classes", StringComparison.OrdinalIgnoreCase))
        {
            WindowsShellIntegration.NotifyFileAssociationsChanged();
        }
    }

    private static bool SetValueIfDifferent(RegistryKey key, string? name, string value)
    {
        if (key.GetValue(name) is string existing && string.Equals(existing, value, StringComparison.Ordinal))
        {
            return false;
        }

        key.SetValue(name, value);
        return true;
    }
}
