using GameDeck.Core.Combinations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GameDeck.Persistence.Combinations;

internal sealed class CombinationIdConverter() : ValueConverter<CombinationId, Guid>(id => id.Value, value => new CombinationId(value));
