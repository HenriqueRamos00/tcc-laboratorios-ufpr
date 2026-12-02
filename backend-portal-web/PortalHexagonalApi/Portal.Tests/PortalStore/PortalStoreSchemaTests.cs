using Microsoft.EntityFrameworkCore;

using Portal.Adapters.PortalStore;

using Xunit;

namespace Portal.Tests.PortalStore;

public sealed class PortalStoreSchemaTests
{
    [Fact]
    public void TheModelStillMatchesTheLastMigration()
    {
        using PortalStoreDbContext context = new PortalStoreDesignTimeFactory().CreateDbContext([]);

        Assert.False(context.Database.HasPendingModelChanges());
    }
}
