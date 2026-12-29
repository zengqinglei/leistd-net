import { PagedRequestDto } from '../../../shared/dtos/paged-request.dto';

/**
 * 租户名的合法形态：单个 DNS 标签（按子域名解析时即主机名的一段），与后端
 * `TenantConfiguration.NamePattern` 同源。
 */
export const TENANT_NAME_PATTERN = /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$/;

/** 租户名长度上限（DNS 标签上限），与后端 `TenantConfiguration.MaxNameLength` 一致。 */
export const TENANT_NAME_MAX_LENGTH = 63;

const DOMAIN_LABEL_PATTERN = /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/;

/**
 * 按后端规则规范化一个域名：去空白、去尾点、国际化域名转 ASCII、转小写；须是至少两段的 DNS 主机名，
 * 不带端口、路径、通配符，不是 IP。不合规返回 `null`。只用于去重与格式提示，以服务端校验为准。
 */
export function normalizeTenantDomain(value: string): string | null {
  let name = value.trim().replace(/\.$/, '').toLowerCase();
  // 端口、路径、查询、邮箱本地部分先拒绝：交给 URL 转码时这些部分会被静默丢掉
  if (/[\s/?#@:\\]/.test(name)) {
    return null;
  }
  // 国际化域名交给浏览器转 punycode；能放进主机名位置的才算，带端口、路径的转完也不等于原值
  if (/[^\p{ASCII}]/u.test(name)) {
    try {
      const url = new URL(`http://${name}`);
      name = url.host === url.hostname && url.pathname === '/' ? url.hostname : '';
    } catch {
      return null;
    }
  }
  const labels = name.split('.');
  return name.length <= 253 &&
    labels.length >= 2 &&
    labels.every((label) => DOMAIN_LABEL_PATTERN.test(label)) &&
    // 顶级域不会全是数字：全数字的是 IPv4
    !/^\d+$/.test(labels[labels.length - 1])
    ? name
    : null;
}

export interface TenantOutputDto {
  id: string;
  /** 租户名称，唯一，作为稳定的业务标识（登录时按名称解析租户）。 */
  name: string;
  displayName?: string;
  /** 简短描述，说明该租户的用途。 */
  description?: string;
  /** 停用的租户其用户无法登录。 */
  isActive: boolean;
  creationTime: string;
  /** 站点域名：请求主机名等于其一时直接确定该租户，全平台唯一。无则空数组。 */
  siteHosts: string[];
  /** 登录邮箱域名：登录页按邮箱域名推荐租户，可多个租户共用。无则空数组。 */
  loginEmailDomains: string[];
}

export interface GetTenantsInputDto extends PagedRequestDto {
  keyword?: string;
}

export interface CreateTenantInputDto {
  name: string;
  displayName?: string;
  description?: string;
  /** 租户初始管理员账号。 */
  adminEmail: string;
  adminPassword: string;
  /**
   * 该租户的专属库连接，按名字登记；留空数组即不分库。分库只能在建租户时定案：登记先于播种，
   * 建好后再分库会被 409 拒绝。库须事先建好并迁移；租户与全部连接在同一事务里落库。
   */
  connections?: CreateTenantConnectionInputDto[];
  /** 站点域名，整组登记；省略即不登记。 */
  siteHosts?: string[];
  /** 登录邮箱域名，整组登记；省略即不登记。 */
  loginEmailDomains?: string[];
}

/** 创建租户时登记的一条命名连接。 */
export interface CreateTenantConnectionInputDto {
  /** 连接名，对应使用方服务的连接名；不区分大小写，后端归一化为小写。 */
  name: string;
  connectionString: string;
}

export interface UpdateTenantInputDto {
  name: string;
  displayName?: string;
  /** 描述；整体覆盖，省略与 `null` 都会清空，要保留须把原值一起传回。 */
  description?: string | null;
  /** 站点域名：省略或 `null` 保留原值，`[]` 清空，有值整组替换。 */
  siteHosts?: string[] | null;
  /** 登录邮箱域名：规则同 {@link siteHosts}。 */
  loginEmailDomains?: string[] | null;
}

export interface SetTenantActivationInputDto {
  isActive: boolean;
}
