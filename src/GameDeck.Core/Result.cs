using System.Diagnostics.CodeAnalysis;

namespace GameDeck.Core;

/// <summary>
/// The outcome of an operation that can be refused for an expected reason. Use cases
/// return it instead of throwing, so callers have to handle the refusal.
/// </summary>
public class Result
{
    private static readonly Result _success = new(null);

    protected Result(Error? error) => Error = error;

    /// <summary>Why the operation did not happen; null when it succeeded.</summary>
    public Error? Error { get; }

    [MemberNotNullWhen(false, nameof(Error))]
    public bool Succeeded => Error is null;

    public static Result Success() => _success;

    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static Result<T> Success<T>(T value) => new(value);

    public static Result<T> Failure<T>(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(error);
    }

    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>The outcome of an operation that produces a value when it succeeds.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    internal Result(T value)
        : base(null) => _value = value;

    internal Result(Error error)
        : base(error)
    {
    }

    /// <summary>The value. Reading it from a failed result is a bug, and throws.</summary>
    public T Value => Succeeded
        ? _value!
        : throw new InvalidOperationException($"The operation failed ({Error.Code}); there is no value.");

    public static implicit operator Result<T>(T value) => new(value);

    public static implicit operator Result<T>(Error error) => Failure<T>(error);
}
