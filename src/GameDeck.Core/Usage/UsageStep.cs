using GameDeck.Core.Servers;

namespace GameDeck.Core.Usage;

/// <summary>What the host and the servers used during one step of a <see cref="UsageRange"/>.</summary>
/// <param name="At">The step's start, in UTC.</param>
/// <param name="Host">The whole host; null if no minute of the step was kept.</param>
/// <param name="Servers">The servers that ran during the step, by ID.</param>
public sealed record UsageStep(DateTimeOffset At, UsageSummary? Host, IReadOnlyDictionary<ServerId, UsageSummary> Servers);

/// <summary>What the host or a server used over a stretch of time.</summary>
/// <param name="Memory">The RAM in use, in bytes.</param>
/// <param name="Cpu">The share of the host's CPU, in percent; null if it was not measured.</param>
public sealed record UsageSummary(UsageFigure Memory, UsageFigure? Cpu);
