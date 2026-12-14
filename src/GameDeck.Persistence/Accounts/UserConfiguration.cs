using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Accounts;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    /// <summary>Gives Identity's side tables names that match <c>Users</c>, instead of <c>AspNetUserClaims</c> and so on.</summary>
    public static void NameIdentityTables(ModelBuilder builder)
    {
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
    }

    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");

        builder.Ignore(user => user.UserId);
        builder.Ignore(user => user.IsOwner);
        builder.Ignore(user => user.IsDisabled);

        builder.Property(user => user.Role).HasConversion<string>().HasMaxLength(16);

        // The database itself refuses a second owner, whatever the code above it does.
        builder.HasIndex(user => user.Role)
            .IsUnique()
            .HasFilter("\"Role\" = 'Owner'")
            .HasDatabaseName("IX_Users_SingleOwner");
    }
}
