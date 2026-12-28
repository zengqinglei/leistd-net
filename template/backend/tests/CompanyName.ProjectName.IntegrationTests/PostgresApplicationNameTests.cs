using CompanyName.ProjectName.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CompanyName.ProjectName.IntegrationTests;

public sealed class PostgresApplicationNameTests(ProjectWebApplicationFactory factory)
    : IClassFixture<ProjectWebApplicationFactory>
{
    [Fact]
    public async Task Database_should_see_the_host_name_on_api_connections()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MyProjectDbContext>();

        var name = await db.Database
            .SqlQuery<string>($"SELECT current_setting('application_name') AS \"Value\"")
            .SingleAsync();

        Assert.Equal(factory.Services.GetRequiredService<IHostEnvironment>().ApplicationName, name);
    }
}
