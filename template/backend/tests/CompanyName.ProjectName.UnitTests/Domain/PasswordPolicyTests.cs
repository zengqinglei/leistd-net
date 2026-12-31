#if (LocalIdentity)
using CompanyName.ProjectName.Domain.Users.Errors;
using CompanyName.ProjectName.Domain.Users.Policies;
using Leistd.ExceptionHandling;

namespace CompanyName.ProjectName.UnitTests.Domain;

/// <summary>密码策略：服务端唯一权威，不建宿主就能验的典型领域规则。</summary>
/// <remarks>
/// 这是单元测试该覆盖的形状——纯函数、没有依赖、分支全部可枚举。
/// 超级管理员初始化曾只检查口令非空，因此各服务端入口统一使用 PasswordPolicy 校验。
/// 纯类断言不需要集成测试宿主，实际管理员初始化入口由集成测试 DefaultAdminBootstrapTests 验证。
/// </remarks>
public class PasswordPolicyTests
{
    [Theory]
    [InlineData("aVeryLongPassphrase")]
    [InlineData("correct horse battery staple and then some")]
    [InlineData("tulip-ox")]                        // 不要求大小写、数字或符号
    [InlineData("            x")]                    // 空格计入长度
    public void Long_enough_passwords_are_accepted(string password)
    {
        Assert.True(PasswordPolicy.IsAcceptable(password));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tulipox")]
    public void Missing_or_short_passwords_are_rejected(string? password)
    {
        Assert.False(PasswordPolicy.IsAcceptable(password));
    }

    // 边界差一位就是策略被绕过：长度下限必须精确到字符。
    [Fact]
    public void Minimum_length_boundary_is_exact()
    {
        const string shortest = "Kx9-vT2m";
        Assert.Equal(PasswordPolicy.MinimumLength, shortest.Length);
        Assert.True(PasswordPolicy.IsAcceptable(shortest));
        Assert.False(PasswordPolicy.IsAcceptable(shortest[1..]));
    }

    // 上限只为防御哈希开销型拒绝服务，同样要精确。
    [Fact]
    public void Maximum_length_boundary_is_exact()
    {
        Assert.True(PasswordPolicy.IsAcceptable(new string('a', PasswordPolicy.MaximumLength)));
        Assert.False(PasswordPolicy.IsAcceptable(new string('a', PasswordPolicy.MaximumLength + 1)));
    }

    [Theory]
    [InlineData("12345678")]
    [InlineData("PassWord")]        // 比较不分大小写
    [InlineData("P@ssw0rd")]        // 凑齐四类字符也不算安全
    [InlineData("#1hottie")]        // 以 # 开头的行是密码，不是数据文件的说明
    [InlineData("123456789012")]
    public void Common_passwords_are_rejected(string password)
    {
        var exception = Assert.Throws<BusinessException>(() => PasswordPolicy.Ensure(password, "Password"));
        Assert.Equal(SecurityErrorCodes.PasswordRejected, exception.Code);
    }

    [Fact]
    public void Ensure_passes_silently_for_an_acceptable_password()
    {
        PasswordPolicy.Ensure("aVeryLongPassphrase", "DefaultAdmin:Password");
    }
}
#endif
