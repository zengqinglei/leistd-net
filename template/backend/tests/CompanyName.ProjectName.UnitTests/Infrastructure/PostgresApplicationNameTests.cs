using CompanyName.ProjectName.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;

namespace CompanyName.ProjectName.UnitTests.Infrastructure;

public sealed class PostgresApplicationNameTests
{
    [Theory]
    [InlineData(null, "Host.Name")]
    [InlineData("  ", "Host.Name")]
    [InlineData("deployment-name", "deployment-name")]
    public void Host_name_should_apply_only_when_deployment_sets_none(string? configured, string expected)
    {
        const string variable = "PGAPPNAME";
        var original = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, configured);
            var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { ApplicationName = "Host.Name" });

            builder.SetDefaultPostgresApplicationName();

            Assert.Equal(expected, Environment.GetEnvironmentVariable(variable));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, original);
        }
    }
}
