namespace CompanyName.ProjectName.Application.OpenApplications.Dtos;

/// <summary>更新服务 API；名称与受众不可修改，会话不够新时带上操作者本人的确认身份凭证。</summary>
public record UpdateServiceApiInputDto : ServiceApiSettingsInputDto
{
    /// <summary>停用：不再签发以它为受众的新令牌，已有授权保留。</summary>
    public bool Disabled { get; init; }
}
