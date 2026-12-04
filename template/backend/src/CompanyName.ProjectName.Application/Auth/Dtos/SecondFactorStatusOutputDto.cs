#if (OpenIddictServer)
namespace CompanyName.ProjectName.Application.Auth.Dtos;

/// <summary>用户此刻有没有第二因子（口径见 <c>ISecondFactorStatusAppService</c>）。</summary>
public sealed record SecondFactorStatusOutputDto
{
    /// <summary>为 false 时可豁免二次验证：没有可用方式、也没有拒绝原因。</summary>
    public required bool HasSecondFactor { get; init; }
}
#endif
