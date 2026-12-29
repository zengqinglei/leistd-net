namespace Leistd.MultiTenancy.AspNetCore.Endpoints;

/// <summary>租户管理端点的授权口径，全部必填。</summary>
/// <remarks>组件不内置默认策略，漏配任何一项时映射即抛出。</remarks>
public sealed class TenantManagementEndpointOptions
{
    /// <summary>查询租户列表与详情所需的策略名。</summary>
    public string ReadPolicy { get; set; } = string.Empty;

    /// <summary>创建租户所需的策略名。</summary>
    public string CreatePolicy { get; set; } = string.Empty;

    /// <summary>更新与启停租户所需的策略名。</summary>
    public string UpdatePolicy { get; set; } = string.Empty;

    /// <summary>删除租户所需的策略名。</summary>
    public string DeletePolicy { get; set; } = string.Empty;

    // 缺必填项抛 ArgumentException，ParamName 即属性名
    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ReadPolicy);
        ArgumentException.ThrowIfNullOrWhiteSpace(CreatePolicy);
        ArgumentException.ThrowIfNullOrWhiteSpace(UpdatePolicy);
        ArgumentException.ThrowIfNullOrWhiteSpace(DeletePolicy);
    }
}

/// <summary>匿名租户发现端点的配置。</summary>
public sealed class TenantDiscoveryEndpointOptions
{
    /// <summary>是否映射 <c>POST by-email-domain</c>（按登录邮箱域名发现租户），默认 <see langword="true"/>。</summary>
    public bool MapEmailDomainDiscovery { get; set; } = true;
}

/// <summary>租户连接管理端点的授权口径。</summary>
public sealed class TenantConnectionEndpointOptions
{
    /// <summary>查看与维护连接登记所需的策略名（必填）。</summary>
    public string ManagePolicy { get; set; } = string.Empty;

    internal void Validate() => ArgumentException.ThrowIfNullOrWhiteSpace(ManagePolicy);
}

/// <summary>租户连接机器读端点的授权口径。</summary>
/// <remarks>策略为空的端点不映射，不留无人可用的内部端点。</remarks>
public sealed class TenantConnectionMachineReadEndpointOptions
{
    /// <summary>资源服务读取运行时连接（<c>GET runtime/{tenantId}</c>）、连接名（<c>GET names/{tenantId}</c>）与库目录（<c>GET databases</c>）所需的策略名；为空不映射。</summary>
    public string? RuntimeReadPolicy { get; set; }

    /// <summary>迁移作业枚举迁移目标（<c>GET migration</c>）所需的策略名；为空不映射。</summary>
    public string? MigrationReadPolicy { get; set; }
}
