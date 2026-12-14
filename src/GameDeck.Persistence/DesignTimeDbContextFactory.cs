using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GameDeck.Persistence;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without starting a host.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<GameDeckDbContext>
{
    public GameDeckDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<GameDeckDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
