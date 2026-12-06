namespace Leistd.OperationRecords.Models;

/// <summary>显式指定的操作人：标识、名字快照与所属租户捆绑传递。</summary>
/// <remarks>
/// <para>用于调用方知道"谁做的"、但请求主体不是这个人或没有主体的成功记录，例如匿名链路里已被业务凭据证实的人、
/// 后台作业代用户执行的一步。见 <see cref="Recording.IOperationRecorder"/> 的显式操作人重载。</para>
/// <para>名字是快照，不是外键：改名或销号后仍保留当时的名字。</para>
/// </remarks>
public readonly record struct OperationActor
{
    /// <summary>由标识、可选的名字快照与所属租户构造。</summary>
    /// <param name="id">操作人标识，在所属租户内有意义；空白由记录器在写入前拒绝。</param>
    /// <param name="name">名字快照；空白视为 <see langword="null"/>。</param>
    /// <param name="tenantId">所属租户；<see langword="null"/> 表示宿主操作人。</param>
    public OperationActor(string id, string? name, Guid? tenantId)
    {
        Id = id;
        Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        TenantId = tenantId;
    }

    /// <summary>操作人标识。</summary>
    public string Id { get; }

    /// <summary>操作人名快照；没有时为 <see langword="null"/>。</summary>
    public string? Name { get; }

    /// <summary>操作人所属租户，原样写入 <see cref="OperationRecordInfo.ActorTenantId"/>；<see langword="null"/> 表示宿主操作人。</summary>
    public Guid? TenantId { get; }
}
