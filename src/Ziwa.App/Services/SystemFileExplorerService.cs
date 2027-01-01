using System.ComponentModel;
using System.Diagnostics;
using Ziwa.Application.Abstractions;

namespace Ziwa.App.Services;

public sealed class SystemFileExplorerService : IFileExplorerService
{
    public bool RevealFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            bool fileExists = File.Exists(fullPath);
            string? directory = fileExists ? Path.GetDirectoryName(fullPath) : fullPath;
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return false;
            }

            if (OperatingSystem.IsWindows())
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    UseShellExecute = false,
                };
                if (fileExists)
                {
                    startInfo.ArgumentList.Add($"/select,{fullPath}");
                }
                else
                {
                    startInfo.ArgumentList.Add(directory);
                }

                Process.Start(startInfo);
                return true;
            }

            if (OperatingSystem.IsMacOS())
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "open",
                    UseShellExecute = false,
                };
                if (fileExists)
                {
                    startInfo.ArgumentList.Add("-R");
                    startInfo.ArgumentList.Add(fullPath);
                }
                else
                {
                    startInfo.ArgumentList.Add(directory);
                }

                Process.Start(startInfo);
                return true;
            }

            var linuxInfo = new ProcessStartInfo
            {
                FileName = "xdg-open",
                UseShellExecute = false,
            };
            linuxInfo.ArgumentList.Add(directory);
            Process.Start(linuxInfo);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }
}

public sealed class NoOpFileExplorerService : IFileExplorerService
{
    public bool RevealFile(string filePath) => false;
}
