using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Servers;

internal sealed class ServerPermissionGrantConfiguration : IEntityTypeConfiguration<ServerPermissionGrant>
{
    public void Configure(EntityTypeBuilder<ServerPermissionGrant> builder)
    {
        builder.ToTable("ServerPermissions");
        builder.HasKey(grant => new { grant.UserId, grant.ServerId });

        // A server's grants go with it. Accounts are disabled, never deleted, so grants
        // need no such rule for them.
        builder.HasOne<Server>().WithMany().HasForeignKey(grant => grant.ServerId).OnDelete(DeleteBehavior.Cascade);
    }
}
