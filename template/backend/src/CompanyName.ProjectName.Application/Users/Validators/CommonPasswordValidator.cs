#if (LocalIdentity)
using System.ComponentModel.DataAnnotations;
using CompanyName.ProjectName.Domain.Users.Policies;

namespace CompanyName.ProjectName.Application.Users.Validators;

/// <summary>设置口令的入参共用：常见密码按字段错误返回，提示落在密码框上。</summary>
/// <remarks>先于用例执行，因此找回口令与注册不会为一个注定被拒的口令消耗验证码；权威仍是 <see cref="PasswordPolicy"/>。</remarks>
internal static class CommonPasswordValidator
{
    public static IEnumerable<ValidationResult> Validate(string? password, string memberName)
    {
        if (PasswordPolicy.IsCommon(password))
            yield return new ValidationResult("This password is too common. Choose another one.", [memberName]);
    }
}
#endif
