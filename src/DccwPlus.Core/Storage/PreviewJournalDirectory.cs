namespace DccwPlus.Core.Storage;

public sealed record PreviewJournalInspection<T>(IReadOnlyList<T> Sessions, IReadOnlyList<Guid> Unreadable);

internal static class PreviewJournalDirectory
{
    internal static IReadOnlyList<T> Read<T>(string root, Func<Guid, T?> find, List<Guid>? unreadable = null) where T : class
    {
        string[] directories;
        try { directories = Directory.GetDirectories(root); }
        catch (DirectoryNotFoundException) { return []; }

        var sessions = new List<T>();
        foreach (string directory in directories)
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out Guid id)) continue;
            try
            {
                // A request can exist before its worker has published a state. Find distinguishes that from a read error.
                if (find(id) is { } session) sessions.Add(session);
            }
            catch (Exception ex) when (unreadable is not null && (ex is IOException or InvalidDataException or UnauthorizedAccessException))
            {
                unreadable.Add(id);
            }
        }
        return sessions;
    }
}
