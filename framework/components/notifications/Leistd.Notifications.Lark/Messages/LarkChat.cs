namespace Leistd.Notifications.Lark.Messages;

/// <summary>机器人所在的一个 Lark 群。</summary>
/// <param name="ChatId">群编号，发送时使用。</param>
/// <param name="Name">群名称。</param>
public sealed record LarkChat(string ChatId, string Name);
