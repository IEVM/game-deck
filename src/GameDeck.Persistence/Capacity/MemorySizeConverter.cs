using GameDeck.Core;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GameDeck.Persistence.Capacity;

/// <summary>Stores amounts of memory in bytes.</summary>
internal sealed class MemorySizeConverter() : ValueConverter<MemorySize, long>(memory => memory.Bytes, bytes => new MemorySize(bytes));
