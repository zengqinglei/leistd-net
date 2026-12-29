namespace Leistd.OperationRecords.Models;

/// <summary>最近处理过的一个对象，取最后一次操作的内容。</summary>
/// <param name="TargetType">对象类型，取自动作定义。</param>
/// <param name="TargetId">对象标识。</param>
/// <param name="TargetName">对象名快照。</param>
/// <param name="Action">最后一次操作的动作码。</param>
/// <param name="CreationTime">最后一次操作的时间（UTC）。</param>
public sealed record RecentOperationTarget(
    string TargetType,
    string TargetId,
    string? TargetName,
    string Action,
    DateTime CreationTime);
