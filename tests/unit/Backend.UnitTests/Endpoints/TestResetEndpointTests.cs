using Microsoft.EntityFrameworkCore;
using WorkflowApp.Api.Endpoints;
using WorkflowApp.Persistence;

namespace WorkflowApp.Backend.UnitTests.Endpoints;

public sealed class TestResetEndpointTests
{
    [Fact]
    public void Reset_deletes_every_model_table_except_the_data_protection_keys()
    {
        // Building the model needs no database connection.
        using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").Options);
        var modelTables = context.Model.GetEntityTypes().Select(entity => entity.GetTableName()!).ToHashSet();
        modelTables.Remove("data_protection_keys");

        Assert.Equal(modelTables.Order(), TestResetEndpoint.DeletedTables.Order());
    }
}
