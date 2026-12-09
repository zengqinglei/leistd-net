//#if (LocalIdentity)
import { TenantConnectionDto } from '../../src/app/features/platform/dtos/tenant-connection.dto';
import { TenantOutputDto } from '../../src/app/features/platform/dtos/tenant.dto';
//#endif
//#if (IncludeDistributedEvents)
import { DISTRIBUTED_EVENT_TENANTS } from './distributed-events';
//#endif

/** 一条连接登记；Mock 不保存连接串（真实后端加密存储、从不返回）。 */
export interface MockTenantConnection {
  name: string;
  version: number;
}

export interface MockTenant {
  id: string;
  name: string;
  displayName?: string;
  description?: string;
  isActive: boolean;
  creationTime: string;
  /** 该租户已登记的连接，按名字唯一；空数组即不单独分库。 */
  connections: MockTenantConnection[];
  /** 站点域名（规范化后），全平台唯一。 */
  siteHosts: string[];
  /** 登录邮箱域名（规范化后），可多个租户共用。 */
  loginEmailDomains: string[];
}

// 一启用一停用：覆盖登录页「租户已停用」与登录 403 的演示路径。
// 连接也一空一多：空数组是"不分库"那一档，globex 的两条覆盖"同一租户在多个服务各登记一条"。
// 登录邮箱域名：group.example 由 acme 与 initech 共用（登录页多命中要选），acme.example 只有 acme（单命中自动选中）。
export const TENANTS: MockTenant[] = [
  //#if (IncludeDistributedEvents)
  {
    id: DISTRIBUTED_EVENT_TENANTS[0],
    name: 'portal-east',
    displayName: '门户-华东',
    isActive: true,
    creationTime: '2025-05-01T00:00:00Z',
    connections: [],
    siteHosts: [],
    loginEmailDomains: [],
  },
  {
    id: DISTRIBUTED_EVENT_TENANTS[1],
    name: 'portal-south',
    displayName: '门户-华南',
    isActive: true,
    creationTime: '2025-05-02T00:00:00Z',
    connections: [{ name: 'default', version: 1 }],
    siteHosts: [],
    loginEmailDomains: [],
  },
  //#endif
  {
    id: 'tenant_acme',
    name: 'acme',
    displayName: 'Acme Corp',
    description: '示例租户：不单独分库',
    isActive: true,
    creationTime: '2025-03-01T00:00:00Z',
    connections: [],
    siteHosts: ['portal.acme.example'],
    loginEmailDomains: ['acme.example', 'group.example'],
  },
  {
    id: 'tenant_globex',
    name: 'globex',
    displayName: 'Globex Inc',
    //#if (TenantWorkspace)
    isActive: true,
    //#else
    isActive: false,
    //#endif
    creationTime: '2025-04-15T00:00:00Z',
    connections: [
      { name: 'default', version: 3 },
      { name: 'billing', version: 1 },
    ],
    siteHosts: [],
    loginEmailDomains: ['globex.example'],
  },
  {
    id: 'tenant_initech',
    name: 'initech',
    displayName: 'Initech Ltd',
    isActive: true,
    creationTime: '2025-04-20T00:00:00Z',
    connections: [],
    siteHosts: [],
    loginEmailDomains: ['group.example'],
  },
];
//#if (LocalIdentity)

export function toTenantOutput(tenant: MockTenant): TenantOutputDto {
  return {
    id: tenant.id,
    name: tenant.name,
    displayName: tenant.displayName,
    description: tenant.description,
    isActive: tenant.isActive,
    creationTime: tenant.creationTime,
    siteHosts: [...tenant.siteHosts],
    loginEmailDomains: [...tenant.loginEmailDomains],
  };
}

/** 连接投影：只给名字与版本，任何情况下都不返回连接串。 */
export function toTenantConnection(
  tenant: MockTenant,
  connection: MockTenantConnection,
): TenantConnectionDto {
  return {
    tenantId: tenant.id,
    name: connection.name,
    version: connection.version,
  };
}
//#endif
