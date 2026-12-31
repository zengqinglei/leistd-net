namespace Leistd.Notifications.Chats;

/// <summary>聊天消息没有确认送达。</summary>
/// <remarks>消息文本不含收件地址、令牌与密钥。调用方自己取消时抛 <see cref="OperationCanceledException"/>，不归入此类。</remarks>
/// <param name="failure">失败分类。</param>
/// <param name="message">失败说明。</param>
/// <param name="code">平台返回的错误码；没有时为 HTTP 状态码，没有收到响应时为 <see langword="null"/>。</param>
/// <param name="retryAfter">平台要求的等待时间；没有给出时为 <see langword="null"/>。</param>
/// <param name="innerException">底层异常。</param>
public sealed class ChatDeliveryException(
    ChatDeliveryFailure failure,
    string message,
    string? code = null,
    TimeSpan? retryAfter = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>失败分类，决定能否重发。</summary>
    public ChatDeliveryFailure Failure { get; } = failure;

    /// <summary>平台返回的错误码；没有时为 HTTP 状态码，没有收到响应时为 <see langword="null"/>。</summary>
    public string? Code { get; } = code;

    /// <summary>平台要求的等待时间；没有给出时为 <see langword="null"/>。</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
