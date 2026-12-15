using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace CompanyName.ProjectName.IntegrationTests;

/// <summary>服务端前缀下未匹配的路径答 404，不落到前端外壳；前端路由照常回退到 index.html。</summary>
public sealed class SpaServerPathFallbackTests : IDisposable
{
    private readonly DirectoryInfo webRoot = Directory.CreateTempSubdirectory("spa-fallback-");

    [Fact]
    public async Task Unmatched_server_paths_return_404_and_frontend_routes_fall_back_to_the_shell()
    {
        await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "shell");

        using var factory = new ProjectWebApplicationFactory();
        using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting(WebHostDefaults.WebRootKey, webRoot.FullName));
        using var client = ProjectWebApplicationFactory.CreateProjectClient(host);

        var statuses = new Dictionary<string, HttpStatusCode>();
        foreach (var path in new[] { "/api/x", "/internal/x", "/healthz/x", "/hubs/x", "/connect/x", "/.well-known/x", "/workspace/x" })
        {
            statuses[path] = (await client.GetAsync(path)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, statuses["/workspace/x"]);
        Assert.All(statuses.Where(pair => pair.Key != "/workspace/x"), pair => Assert.Equal(HttpStatusCode.NotFound, pair.Value));
    }

    public void Dispose() => webRoot.Delete(recursive: true);
}
