// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

namespace SweetPotatoManager.Services;

internal static class InstallPaths
{
    internal static string? Resolve(string input, bool importing)
    {
        var path = input.Trim().Trim('"');
        if (!Path.IsPathFullyQualified(path)) return null;
        try
        {
            var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (Path.GetFileName(directory).Equals("SweetPotatoClient", StringComparison.OrdinalIgnoreCase) ||
                importing && AppEnvironment.IsClientCandidate(directory)) return directory;
            return Path.Combine(directory, "SweetPotatoClient");
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { return null; }
    }

    internal static bool CanBackUp(string target) =>
        Path.GetFileName(target).Equals("SweetPotatoClient", StringComparison.OrdinalIgnoreCase) &&
        AppEnvironment.IsClientCandidate(target) && new DirectoryInfo(target).LinkTarget == null;
}
