using Leistd.OperationRecords.Stores;

namespace Leistd.OperationRecords.Models;

/// <summary>查询某人最近处理过的对象时的条件，供 <see cref="IOperationRecordReader.GetRecentTargetsAsync"/> 使用。</summary>
public sealed record RecentOperationTargetCriteria
{
    /// <summary>操作人标识，逐字匹配。</summary>
    public required string ActorId { get; init; }

    /// <summary>操作人自己所属的租户；宿主主体为 <see langword="null"/>。标识只在所属租户内唯一，两者都相同才算同一人。</summary>
    public Guid? ActorTenantId { get; init; }

    /// <summary>计入的动作码及其对象类型；不在其中的动作不计入。</summary>
    public required IReadOnlyDictionary<string, string> TargetTypes { get; init; }

    /// <summary>起始时刻（含），UTC；为空不设下界。</summary>
    public DateTime? StartTime { get; init; }

    /// <summary>最多返回多少个对象。</summary>
    public required int Limit { get; init; }
}
