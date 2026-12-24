using System.IO;

namespace BSS.App.Wpf;

internal static class SequenceFolder
{
    /// <summary>
    /// The nearest data/sequences at or above the program folder: its own copy when published, the
    /// repository's when run from bin. If there is none, the path where a published app would have it.
    /// </summary>
    public static string Find()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "data", "sequences");
            if (Directory.Exists(candidate))
                return candidate;
        }
        return Path.Combine(AppContext.BaseDirectory, "data", "sequences");
    }
}
