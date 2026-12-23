using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GameDeck.Core.Catalog;

/// <summary>
/// One step of a game's update, from the fixed set the panel runs. In a manifest a step is
/// written as <c>stop</c> or <c>start</c>, or as a mapping of one field with its text:
/// <c>delete: steamapps/appmanifest_*.acf</c> or <c>wait-for-log: Server is ready</c>.
/// </summary>
[JsonConverter(typeof(GameStepConverter))]
public sealed partial record GameStep(GameStepKind Kind, string? Text = null)
{
    /// <summary>The most steps an update may have.</summary>
    public const int MaxSteps = 20;

    /// <summary>The most characters of a step's text.</summary>
    public const int MaxTextLength = 200;

    // A folder: not . or .., and none of / \ : * ? or a control character.
    private const string FolderPart = @"(?!\.\.?(/|$))[^/\\:*?\x00-\x1f]+";

    // A file name, which may hold * and ?.
    private const string FilePart = @"(?!\.\.?$)[^/\\:\x00-\x1f]+";

    /// <summary>
    /// The files a delete step names, inside the server's data folder: folders separated by
    /// /, none of them . or .., then a file name, in which * and ? may stand for characters.
    /// </summary>
    public const string FilesPattern = "^(" + FolderPart + "/)*" + FilePart + "$";

    /// <summary>The text a wait-for-log step looks for: on one line, without control characters.</summary>
    public const string LogTextPattern = @"^[^\x00-\x1f\x7f-\x9f]+$";

    /// <summary>The names of the steps, as manifests write them, and what each does.</summary>
    public static IReadOnlyDictionary<GameStepKind, string> Names { get; } = new Dictionary<GameStepKind, string>
    {
        [GameStepKind.Stop] = "stop",
        [GameStepKind.Start] = "start",
        [GameStepKind.Delete] = "delete",
        [GameStepKind.WaitForLog] = "wait-for-log",
    };

    private static readonly Dictionary<string, GameStepKind> _byName = Names.ToDictionary(name => name.Value, name => name.Key, StringComparer.Ordinal);

    /// <summary>What a step must look like, for messages.</summary>
    internal const string Forms = "stop, start, or a mapping of delete or wait-for-log to its text, such as delete: steamapps/appmanifest_*.acf";

    /// <summary>Whether the steps can be run as an update: the reasons, said for a person, if not; each step's at its place in the list.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<GameStep> steps, string field)
    {
        ArgumentNullException.ThrowIfNull(steps);

        var problems = new List<string>();
        if (steps.Count > 0 && steps[0].Kind != GameStepKind.Stop)
        {
            problems.Add($"{field} must start with stop, so the panel can make an undo point of the world before anything changes.");
        }

        var started = false;
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var at = $"{field}[{index}]";
            switch (step.Kind)
            {
                case GameStepKind.Start:
                    started = true;
                    break;
                case GameStepKind.Stop:
                    started = false;
                    break;
                case GameStepKind.Delete when step.Text is not { Length: > 0 and <= MaxTextLength } files || !Files().IsMatch(files):
                    problems.Add($"{at} delete must name files inside the server's data folder, such as steamapps/appmanifest_*.acf: folders separated by /, none of them . or .., then a file name, in which * and ? may stand for characters; at most {MaxTextLength} characters.");
                    break;
                case GameStepKind.WaitForLog when step.Text is not { Length: > 0 and <= MaxTextLength } text || !LogText().IsMatch(text):
                    problems.Add($"{at} wait-for-log must be the text of a log line, or part of one, on one line, from 1 to {MaxTextLength} characters long.");
                    break;
                case GameStepKind.WaitForLog when !started:
                    problems.Add($"{at} wait-for-log must come after a start, as only a running server writes to its log.");
                    break;
            }
        }

        return problems;
    }

    /// <summary>What the step does, in words for a person, such as "delete steamapps/appmanifest_*.acf".</summary>
    public string Describe() => Kind switch
    {
        GameStepKind.Stop => "stop the server",
        GameStepKind.Start => "start the server",
        GameStepKind.Delete => $"delete {Text}",
        _ => $"wait until the log says \u201c{Text}\u201d",
    };

    /// <summary>The step as a manifest writes it.</summary>
    internal JsonNode? ToNode() => Kind switch
    {
        GameStepKind.Stop or GameStepKind.Start => JsonValue.Create(Names[Kind]),
        _ => new JsonObject { [Names[Kind]] = Text },
    };

    /// <summary>The step a manifest's node writes; null if it is not one.</summary>
    internal static GameStep? FromNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonValue value when value.GetValueKind() == JsonValueKind.String
                && _byName.TryGetValue(value.GetValue<string>(), out var kind)
                && kind is GameStepKind.Stop or GameStepKind.Start:
                return new GameStep(kind);
            case JsonObject { Count: 1 } mapping when mapping.First() is var (name, text)
                && _byName.TryGetValue(name, out var kind)
                && kind is GameStepKind.Delete or GameStepKind.WaitForLog
                && text is JsonValue written && written.GetValueKind() == JsonValueKind.String:
                return new GameStep(kind, written.GetValue<string>());
            default:
                return null;
        }
    }

    [GeneratedRegex(FilesPattern)]
    private static partial Regex Files();

    [GeneratedRegex(LogTextPattern)]
    private static partial Regex LogText();
}

/// <summary>What a step of an update does.</summary>
public enum GameStepKind
{
    /// <summary>Stops the server, if it runs; the panel then makes an undo point of the world.</summary>
    Stop,

    /// <summary>Starts the server again, if it ran before the update.</summary>
    Start,

    /// <summary>Deletes the files the text names, inside the server's data folder; only files, never folders.</summary>
    Delete,

    /// <summary>Waits until the server's log has a line holding the text.</summary>
    WaitForLog,
}

/// <summary>Reads and writes a step as a manifest does; <see cref="GameManifestReader"/> checks its form first.</summary>
internal sealed class GameStepConverter : JsonConverter<GameStep>
{
    public override GameStep Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        GameStep.FromNode(JsonNode.Parse(ref reader)) ?? throw new JsonException($"A step must be {GameStep.Forms}.");

    public override void Write(Utf8JsonWriter writer, GameStep value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        value.ToNode()!.WriteTo(writer, options);
    }
}
