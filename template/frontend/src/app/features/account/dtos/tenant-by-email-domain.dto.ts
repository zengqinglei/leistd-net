/** 按登录邮箱域名查租户的请求：只收域名段，不收完整邮箱。 */
export interface TenantsByEmailDomainInputDto {
  domain: string;
}

/** 登记了该邮箱域名的一个启用租户：只有名称与显示名。 */
export interface EmailDomainTenantOutputDto {
  name: string;
  displayName?: string | null;
}

/** 按登录邮箱域名查租户的结果：命中 0、1、多个都是同一形状，按名称排序。 */
export interface TenantsByEmailDomainOutputDto {
  tenants: EmailDomainTenantOutputDto[];
}
