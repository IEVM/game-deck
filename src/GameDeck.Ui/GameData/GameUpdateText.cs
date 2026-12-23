using GameDeck.Core.Catalog;

namespace GameDeck.Ui.GameData;

/// <summary>How the panel says what updating a server's game does, before it begins.</summary>
public static class GameUpdateText
{
    /// <summary>
    /// What the update does, as one sentence: the steps it runs, with the undo point after
    /// the first stop. A server that is off stays off, so the steps that stop it again,
    /// start it and wait for its log are left out.
    /// </summary>
    public static string Of(IReadOnlyList<GameStep> steps, string world, bool running)
    {
        ArgumentNullException.ThrowIfNull(steps);

        var said = new List<string>();
        var stopped = false;
        foreach (var step in steps)
        {
            if (step.Kind == GameStepKind.Stop)
            {
                // Stopping one that is off does nothing.
                if (!stopped)
                {
                    said.Add(running ? $"stop it and keep an undo point of {world}" : $"keep an undo point of {world}");
                }
                else if (running)
                {
                    said.Add("stop it again");
                }

                stopped = true;
            }
            else if (step.Kind == GameStepKind.Start)
            {
                if (running)
                {
                    said.Add("start it again");
                }
            }
            else if (running || step.Kind != GameStepKind.WaitForLog)
            {
                said.Add(step.Describe());
            }
        }

        var list = said.Count == 1 ? said[0] : $"{string.Join(", ", said[..^1])} and {said[^1]}";
        return running
            ? $"Everyone playing on it is disconnected until it is back. The panel will {list}."
            : $"It stays off. The panel will {list}.";
    }
}
