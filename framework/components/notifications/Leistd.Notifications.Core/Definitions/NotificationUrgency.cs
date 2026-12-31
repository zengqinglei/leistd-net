using System.Text.Json.Serialization;

namespace Leistd.Notifications.Definitions;

/// <summary>通知的轻重，由通知类型决定。</summary>
/// <remarks>JSON 里写作 <c>"normal"</c> / <c>"urgent"</c>，REST 与 SignalR 相同，不依赖宿主的枚举序列化配置。</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<NotificationUrgency>))]
public enum NotificationUrgency
{
    /// <summary>普通：知道即可，或可以稍后处理。</summary>
    [JsonStringEnumMemberName("normal")]
    Normal,

    /// <summary>紧急：不马上处理就会造成损失或中断。</summary>
    [JsonStringEnumMemberName("urgent")]
    Urgent
}
