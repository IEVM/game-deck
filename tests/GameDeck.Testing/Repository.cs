namespace GameDeck.Testing;

/// <summary>Files of the repository the tests run in, such as deploy/socket-proxy.env.</summary>
public static class Repository
{
    /// <summary>The full path of the file, given from the repository's root.</summary>
    public static string File(string path)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (System.IO.File.Exists(Path.Combine(directory.FullName, "GameDeck.slnx")))
            {
                return Path.Combine(directory.FullName, path);
            }
        }

        throw new InvalidOperationException("The tests run outside the repository.");
    }
}
