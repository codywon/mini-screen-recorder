using System.IO;
using Wpf = System.Windows;
using Imaging = System.Windows.Media.Imaging;

namespace MiniRec.Services;

internal static class ScreenshotSaveHelper
{
    private static string? NormalizeDirectoryPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
        }
        catch
        {
            return null;
        }
    }

    public static bool AreSameDirectory(string? a, string? b)
    {
        string? na = NormalizeDirectoryPath(a);
        string? nb = NormalizeDirectoryPath(b);
        return na is not null &&
               nb is not null &&
               string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryExtractDirectory(string? filePath, out string directory)
    {
        directory = string.Empty;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        string? rawDir;
        try
        {
            rawDir = Path.GetDirectoryName(filePath);
        }
        catch
        {
            return false;
        }

        string? normalized = NormalizeDirectoryPath(rawDir);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        directory = normalized;
        return true;
    }

    private static bool DirectoryExistsSafe(string path, int uncTimeoutMs = 800)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // shortcut: UNC timeout leaves the background probe running until OS SMB timeout; fine for occasional single-user saves, switch to native async/cancellation if used in bulk.
            try
            {
                Task<bool> probeTask = Task.Run(() => Directory.Exists(path));
                return probeTask.Wait(uncTimeoutMs) && probeTask.Result;
            }
            catch
            {
                return false;
            }
        }

        return Directory.Exists(path);
    }

    public static string ResolveInitialDirectory(string? rememberedDir, string? defaultDirOverride = null)
    {
        string? normalized = NormalizeDirectoryPath(rememberedDir);
        if (!string.IsNullOrEmpty(normalized) && DirectoryExistsSafe(normalized))
        {
            return normalized;
        }

        string fallbackDefault = NormalizeDirectoryPath(defaultDirOverride)
            ?? AppConfig.GetDefaultScreenshotDirectory();

        try
        {
            Directory.CreateDirectory(fallbackDefault);
            if (Directory.Exists(fallbackDefault))
            {
                return fallbackDefault;
            }
        }
        catch
        {
            // Fall through to standard user folders.
        }

        string[] systemFallbacks =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        ];

        foreach (string candidate in systemFallbacks)
        {
            string? normCandidate = NormalizeDirectoryPath(candidate);
            if (!string.IsNullOrEmpty(normCandidate) && DirectoryExistsSafe(normCandidate))
            {
                return normCandidate;
            }
        }

        return string.Empty;
    }

    public static bool TrySavePngWithDialog(
        Wpf.Window owner,
        Imaging.BitmapSource bitmap,
        string filePrefix,
        Func<string?> getRememberedDir,
        Action<string> onSaved,
        out string? savedFilePath,
        out string? errorMessage)
    {
        savedFilePath = null;
        errorMessage = null;

        string initialDir = ResolveInitialDirectory(getRememberedDir());
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"{filePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            Filter = "PNG 图片 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            RestoreDirectory = false
        };

        if (!string.IsNullOrEmpty(initialDir))
        {
            dialog.InitialDirectory = initialDir;
        }

        if (dialog.ShowDialog(owner) != true)
        {
            return false;
        }

        try
        {
            var encoder = new Imaging.PngBitmapEncoder();
            encoder.Frames.Add(Imaging.BitmapFrame.Create(bitmap));
            using (FileStream fs = File.Create(dialog.FileName))
            {
                encoder.Save(fs);
            }

            savedFilePath = dialog.FileName;
            onSaved(dialog.FileName);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }
}
