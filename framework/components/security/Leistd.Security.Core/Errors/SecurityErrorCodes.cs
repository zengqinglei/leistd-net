namespace Leistd.Security.Errors;

/// <summary>安全组件的错误码。</summary>
public static class SecurityErrorCodes
{
    /// <summary>操作要求近期完成多因素认证。</summary>
    public const string StepUpRequired = "Security:StepUpRequired";
}
