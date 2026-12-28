using Microsoft.Extensions.Hosting;

namespace CompanyName.ProjectName.Infrastructure.Persistence;

/// <summary>为本进程的 PostgreSQL 连接设置服务名，供 <c>pg_stat_activity</c> 区分连接来自哪个服务或作业。</summary>
public static class PostgresApplicationNameExtensions
{
    private const string EnvironmentVariable = "PGAPPNAME";

    /// <summary>未设置环境变量 <c>PGAPPNAME</c> 时，以宿主应用名作为连接的默认服务名。</summary>
    /// <remarks>
    /// 须在首次连库前调用，创建宿主 builder 后立即调用即可。经环境变量设置，本进程的所有连接都生效，
    /// 包括租户独立库与不经 DbContext 的连接；连接串显式写了 <c>Application Name</c> 时以连接串为准。
    /// </remarks>
    /// <param name="builder">宿主 builder</param>
    public static void SetDefaultPostgresApplicationName(this IHostApplicationBuilder builder)
    {
        // 直接读环境变量而不是 IConfiguration：驱动只认环境变量，写在 appsettings 里的同名键对它无效
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentVariable)))
        {
            Environment.SetEnvironmentVariable(EnvironmentVariable, builder.Environment.ApplicationName);
        }
    }
}
