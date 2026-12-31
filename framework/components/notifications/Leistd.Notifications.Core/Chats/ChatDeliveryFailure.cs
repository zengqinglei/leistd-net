namespace Leistd.Notifications.Chats;

/// <summary>聊天消息没有确认送达时，调用方能否重发。</summary>
public enum ChatDeliveryFailure
{
    /// <summary>平台明确拒绝，如凭据错误、机器人不在群里；原样重发仍会失败。</summary>
    Rejected,

    /// <summary>确定没有发出，如被限流、连接未建立；可以重发。</summary>
    Retryable,

    /// <summary>请求已发出但没有得到结果，如超时；重发可能产生重复消息。</summary>
    Unknown
}
