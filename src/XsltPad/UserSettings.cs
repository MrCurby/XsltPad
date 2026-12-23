using System.Text.Json;
using XsltPad.Layout;

namespace XsltPad;

/// <summary>What the program remembers until the next start.</summary>
public sealed class UserSettings
{
    public const double SmallestFontSize = 8;
    public const double LargestFontSize = 40;

    private const int MaximumRecentFiles = 10;

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolderOption.DoNotVerify
        ),
        "XsltPad",
        "settings.json"
    );

    /// <summary>"Light", "Dark", or null to follow the system.</summary>
    public string? Theme { get; set; }

    public EditorColors EditorColors { get; set; } = EditorColors.Calm;

    public double FontSize { get; set; } = 13;

    public bool WordWrap { get; set; }

    public bool ShowBlocks { get; set; } = true;

    public bool ProposeWhileTyping { get; set; } = true;

    public bool CloseTags { get; set; } = true;

    public bool IndentWhileTyping { get; set; } = true;

    public bool RunWhileTyping { get; set; }

    public double WindowWidth { get; set; } = 1280;

    public double WindowHeight { get; set; } = 800;

    public bool IsWindowMaximized { get; set; }

    public WorkspaceLayout? Layout { get; set; }

    /// <summary>The files that were open at the end; they are opened again.</summary>
    public List<string> LastStylesheets { get; set; } = [];

    /// <summary>The one of them whose tab was selected.</summary>
    public string? SelectedStylesheet { get; set; }

    public string? LastInput { get; set; }

    /// <summary>Newest first.</summary>
    public List<string> RecentStylesheets { get; set; } = [];

    public List<string> RecentInputs { get; set; } = [];

    public List<string> RecentOutputs { get; set; } = [];

    /// <summary>The file for the output of each stylesheet, by the path of the stylesheet.</summary>
    public Dictionary<string, string> OutputFiles { get; set; } = [];

    public static UserSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(FilePath)) ?? new UserSettings();
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // Not there yet, or damaged: start with the defaults.
            return new UserSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Forgetting the settings is no reason to disturb anyone who closes the program.
        }
    }

    public static void AddRecentFile(List<string> recentFiles, string path)
    {
        recentFiles.Remove(path);
        recentFiles.Insert(0, path);
        if (recentFiles.Count > MaximumRecentFiles)
        {
            recentFiles.RemoveRange(MaximumRecentFiles, recentFiles.Count - MaximumRecentFiles);
        }
    }
}
