using System.ComponentModel.DataAnnotations;
using Leistd.Data.Paging;

namespace Leistd.EventBus.Distributed.Management;

// 三个管理列表共用的排序：只开放有 (Status, LastModificationTime) 索引支撑的最近状态变化时刻
internal static class DistributedEventSorting
{
    private const string Field = "lastModificationTime";

    /// <summary>返回是否倒序；<see langword="null"/> 表示未指定排序，用列表默认顺序。</summary>
    public static bool? ParseDescending(string? sorting)
    {
        if (string.IsNullOrWhiteSpace(sorting))
        {
            return null;
        }

        var parts = sorting.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length <= 2 && Is(parts[0], Field))
        {
            var direction = parts.Length == 2 ? parts[1] : "asc";
            if (Is(direction, "asc"))
            {
                return false;
            }

            if (Is(direction, "desc"))
            {
                return true;
            }
        }

        throw new ValidationException(
            new ValidationResult($"Sorting must be '{Field} asc' or '{Field} desc'.", [nameof(PageRequest.Sorting)]), null, sorting);
    }

    private static bool Is(string value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
