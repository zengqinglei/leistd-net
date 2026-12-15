import { MockException } from '../core/models';
//#if (Impersonation)
import { MockRole, ROLES } from '../data/authorization';
//#endif
import { MockTenant, TENANTS } from '../data/tenant';
//#if (Impersonation)
import { MockUser, USERS } from '../data/user';
import {
  getMockImpersonator,
  getMockSessionTenantKey,
  getMockSessionUserId,
  setMockSessionTenantKey,
  setMockSessionUserId,
} from '../utils/current-user';
//#endif
import {
  createTenant,
  deleteTenant,
  findTenantsByEmailDomain,
  getTenantByHost,
  getTenantById,
  getTenantConnections,
  removeTenantConnection,
  setTenantConnection,
  TENANT_API,
  updateTenant,
} from './tenant';

/**
 * Mock 与真实后端的契约对齐：Mock 是 `useMock` 模式下的后端，契约加了字段而 Mock 没跟上时，
 * 只在 Mock 模式下表现为"填了保存、值没了"。
 */
describe('tenant mock', () => {
  let snapshot: MockTenant[];

  beforeEach(() => {
    // 连接数组必须逐条复制：浅拷贝下 connections 仍是同一个数组，
    // 一个用例登记的连接会漏给下一个用例，断言"列表为空"就再也测不准了。
    snapshot = TENANTS.map((tenant) => ({
      ...tenant,
      connections: tenant.connections.map((connection) => ({ ...connection })),
    }));
  });

  afterEach(() => {
    TENANTS.length = 0;
    TENANTS.push(...snapshot);
  });

  function create(description?: string) {
    return createTenant({
      name: `probe-${Math.random().toString(36).slice(2, 8)}`,
      displayName: 'Probe Inc.',
      description,
      adminEmail: 'probe@example.test',
      adminPassword: 'MockTenant!Adm1n',
    });
  }

  /** 断言抛出的是带指定状态码的 MockException——状态码就是契约的一部分。 */
  function expectStatus(action: () => unknown, status: number): void {
    let thrown: unknown;
    try {
      action();
    } catch (error) {
      thrown = error;
    }

    expect(thrown).toBeInstanceOf(MockException);
    expect((thrown as MockException).status).toBe(status);
  }

  it('persists the description given on create and returns it on read', () => {
    const created = create('华东区自营资金账户');

    expect(created.description).toBe('华东区自营资金账户');
    expect(getTenantById(created.id).description).toBe('华东区自营资金账户');
  });

  it('can change the description on update', () => {
    const created = create('原始描述');

    const updated = updateTenant(created.id, { name: created.name, description: '改过的描述' });

    expect(updated.description).toBe('改过的描述');
  });

  // 与后端一致：PUT 是整体覆盖，省略描述等于清空，没有"不传即保留原值"这一档。
  // 两者不一致时，Mock 模式下会看到"清空没生效"，真实后端下却生效。
  it('clears the description when it is omitted on update', () => {
    const created = create('原始描述');

    expect(updateTenant(created.id, { name: created.name }).description).toBeUndefined();
    expect(getTenantById(created.id).description).toBeUndefined();
  });

  it('treats a blank description as cleared', () => {
    const created = create('原始描述');

    expect(
      updateTenant(created.id, { name: created.name, description: '   ' }).description,
    ).toBeUndefined();
  });

  // 路由顺序：by-host 必须排在 :id 之前，否则会被当成一个 id 走错分支。
  it('registers the by-host probe and the three connection routes, with the probe before the by-id lookup', () => {
    const routes = Object.keys(TENANT_API);

    expect(routes).toContain('GET /api/v1/public/tenants/by-host');
    expect(routes).toContain('POST /api/v1/public/tenants/by-email-domain');
    expect(routes).toContain('GET /api/v1/tenant-connections/:tenantId');
    expect(routes).toContain('PUT /api/v1/tenant-connections/:tenantId/:name');
    expect(routes).toContain('DELETE /api/v1/tenant-connections/:tenantId/:name');
    expect(routes.indexOf('GET /api/v1/public/tenants/by-host')).toBeLessThan(
      routes.indexOf('GET /api/v1/tenants/:id'),
    );
  });

  // 本机开发不是任何受管域，真实后端在同一条件下也回"域名不表态"——
  // 登录页据此保留记住的租户并允许手选。
  it('returns undecided from the by-host probe', () => {
    expect(getTenantByHost()).toEqual({ decision: 'undecided' });
  });

  // 新建的租户一条登记都没有，这一档就是"不单独分库，各服务用自己配置的库"。
  it('returns an empty connection list for a new tenant', () => {
    expect(getTenantConnections(create().id)).toEqual([]);
  });

  it('lists a registered connection, starting at version 1', () => {
    const created = create();

    const connection = setTenantConnection(created.id, 'billing', {
      expectedVersion: null,
      connectionString: 'Host=db;Database=probe;Password=probe-secret',
    });

    expect(connection).toEqual({ tenantId: created.id, name: 'billing', version: 1 });
    expect(getTenantConnections(created.id)).toEqual([
      { tenantId: created.id, name: 'billing', version: 1 },
    ]);
  });

  // 名字归一化为小写：填 Billing 与 billing 命中同一条，不会变成看着两条、写进去一条。
  it('normalizes connection names to lowercase', () => {
    const created = create();

    expect(
      setTenantConnection(created.id, 'Billing', {
        expectedVersion: null,
        connectionString: 'Host=db;Password=probe-secret',
      }).name,
    ).toBe('billing');

    // 同一个名字再首次登记一次，预期"这条不存在"已经落空
    expectStatus(
      () =>
        setTenantConnection(created.id, 'billing', {
          expectedVersion: null,
          connectionString: 'Host=db;Password=probe-secret',
        }),
      409,
    );
  });

  it('rejects an update on a version mismatch', () => {
    const created = create();
    setTenantConnection(created.id, 'billing', {
      expectedVersion: null,
      connectionString: 'Host=db;Password=probe-secret',
    });

    expectStatus(
      () =>
        setTenantConnection(created.id, 'billing', {
          expectedVersion: 99,
          connectionString: 'Host=db;Password=probe-secret',
        }),
      409,
    );
    expect(getTenantConnections(created.id)[0].version).toBe(1);
  });

  it('treats deleting a missing or already deleted tenant as success', () => {
    const created = create();

    deleteTenant(created.id);
    deleteTenant(created.id);
    deleteTenant('00000000-0000-0000-0000-000000000000');

    expectStatus(() => getTenantById(created.id), 404);
  });

  it('empties the list after deletion and does not delete on a version mismatch', () => {
    const created = create();
    const connection = setTenantConnection(created.id, 'billing', {
      expectedVersion: null,
      connectionString: 'Host=db;Password=probe-secret',
    });

    expectStatus(() => removeTenantConnection(created.id, 'billing', '99'), 409);
    expect(getTenantConnections(created.id).length).toBe(1);

    removeTenantConnection(created.id, 'billing', String(connection.version));

    expect(getTenantConnections(created.id)).toEqual([]);
  });

  // 连接串只写：Mock 不保存它，登记返回、列表与库里的数据都不能出现它
  it('keeps connection strings out of the mock data and every response', () => {
    const created = create();

    const connection = setTenantConnection(created.id, 'billing', {
      expectedVersion: null,
      connectionString: 'Host=db;Database=probe;Password=probe-secret',
    });

    const stored = TENANTS.find((tenant) => tenant.id === created.id);
    expect(JSON.stringify(connection)).not.toContain('probe-secret');
    expect(JSON.stringify(getTenantConnections(created.id))).not.toContain('probe-secret');
    expect(JSON.stringify(stored)).not.toContain('probe-secret');
  });

  // 分库在建租户这一步定案：连接与租户一起落库，之后不能再补。
  it('registers all named connections given on tenant creation at once', () => {
    const created = createTenant({
      name: `probe-${Math.random().toString(36).slice(2, 8)}`,
      adminEmail: 'probe@example.test',
      adminPassword: 'MockTenant!Adm1n',
      connections: [
        { name: 'default', connectionString: 'Host=db;Database=probe;Password=probe-secret' },
        {
          name: 'BILLING',
          connectionString: 'Host=db;Database=probe-billing;Password=probe-secret',
        },
      ],
    });

    // 名字归一化为小写，与后端一致
    expect(
      getTenantConnections(created.id)
        .map((connection) => connection.name)
        .sort(),
    ).toEqual(['billing', 'default']);
    // 连接串既不回显，也不落进 Mock 的内部数据——存了迟早有人把它读出来
    expect(JSON.stringify(getTenantConnections(created.id))).not.toContain('probe-secret');
    expect(JSON.stringify(created)).not.toContain('probe-secret');
    expect(JSON.stringify(TENANTS.find((tenant) => tenant.id === created.id))).not.toContain(
      'probe-secret',
    );
  });

  // 登录邮箱域名可共用、只是推荐：只回启用租户的名称与显示名，按名称排序；不合规或没人登记都是空列表
  it('discovers tenants by login email domain, shared or unique, skipping inactive ones', () => {
    const names = (domain: string) =>
      findTenantsByEmailDomain({ domain }).tenants.map((tenant) => tenant.name);

    expect(findTenantsByEmailDomain({ domain: 'group.example' })).toEqual({
      tenants: [
        { name: 'acme', displayName: 'Acme Corp' },
        { name: 'initech', displayName: 'Initech Ltd' },
      ],
    });
    expect(names('ACME.example.')).toEqual(['acme']);
    expect(names('nobody.example')).toEqual([]);
    expect(names('not a domain')).toEqual([]);

    TENANTS.find((tenant) => tenant.name === 'initech')!.isActive = false;
    expect(names('group.example')).toEqual(['acme']);
  });

  it('stores normalized, de-duplicated domains on create and makes them discoverable', () => {
    const created = createTenant({
      name: 'probe-domains',
      adminEmail: 'probe@example.test',
      adminPassword: 'MockTenant!Adm1n',
      loginEmailDomains: ['Probe.Example.', 'probe.example'],
      siteHosts: ['portal.probe.example'],
    });

    expect(created.loginEmailDomains).toEqual(['probe.example']);
    expect(getTenantById(created.id).siteHosts).toEqual(['portal.probe.example']);
    expect(findTenantsByEmailDomain({ domain: 'probe.example' }).tenants).toEqual([
      { name: 'probe-domains', displayName: null },
    ]);
  });

  // 两组各自判断：省略保留，[] 清空，有值整组替换
  it('keeps, clears or replaces each domain group on update', () => {
    const update = (value: object) => updateTenant('tenant_acme', { name: 'acme', ...value });

    expect(update({}).siteHosts).toEqual(['portal.acme.example']);
    expect(update({ loginEmailDomains: null }).loginEmailDomains).toEqual([
      'acme.example',
      'group.example',
    ]);
    expect(update({ siteHosts: [] }).siteHosts).toEqual([]);
    expect(update({ loginEmailDomains: ['new.example'] }).loginEmailDomains).toEqual([
      'new.example',
    ]);
    expect(
      findTenantsByEmailDomain({ domain: 'group.example' }).tenants.map((t) => t.name),
    ).toEqual(['initech']);
  });

  // 站点域名全平台唯一：撞了别的租户 409，且这一次的其他改动都不保存
  it('rejects a site host taken by another tenant with 409 and saves nothing', () => {
    let thrown: MockException | undefined;
    try {
      updateTenant('tenant_initech', {
        name: 'initech',
        displayName: 'Renamed',
        siteHosts: ['Portal.Acme.Example'],
      });
    } catch (error) {
      thrown = error as MockException;
    }

    expect(thrown?.status).toBe(409);
    expect(thrown?.error.code).toBe('Tenant:SiteHostTaken');
    expect(getTenantById('tenant_initech')).toMatchObject({
      displayName: 'Initech Ltd',
      siteHosts: [],
    });
    // 同一租户保存自己已有的站点域名不算冲突
    expect(
      updateTenant('tenant_acme', { name: 'acme', siteHosts: ['portal.acme.example'] }).siteHosts,
    ).toEqual(['portal.acme.example']);
  });

  it('rejects a malformed domain with 400', () => {
    expectStatus(
      () => updateTenant('tenant_acme', { name: 'acme', siteHosts: ['*.acme.example'] }),
      400,
    );
    expectStatus(
      () => updateTenant('tenant_acme', { name: 'acme', loginEmailDomains: ['acme.example:25'] }),
      400,
    );
    // 与后端入口一致：非数组、原始条数超限（即使去重后不超）都 400，已有站点域名不被清掉
    const before = getTenantById('tenant_acme').siteHosts;
    expectStatus(
      () => updateTenant('tenant_acme', { name: 'acme', siteHosts: 'portal.acme.example' }),
      400,
    );
    expectStatus(
      () =>
        updateTenant('tenant_acme', {
          name: 'acme',
          loginEmailDomains: Array.from({ length: 21 }, () => 'acme.example'),
        }),
      400,
    );
    expect(getTenantById('tenant_acme').siteHosts).toEqual(before);
  });

  it('returns 400 for two connections with the same name on tenant creation', () => {
    expectStatus(
      () =>
        createTenant({
          name: `probe-${Math.random().toString(36).slice(2, 8)}`,
          adminEmail: 'probe@example.test',
          adminPassword: 'MockTenant!Adm1n',
          connections: [
            { name: 'billing', connectionString: 'Host=a' },
            { name: 'BILLING', connectionString: 'Host=b' },
          ],
        }),
      400,
    );
  });
});
//#if (Impersonation)

/**
 * 模拟登录：拒绝时会话原样保留（不能"拒绝了却已经换了身份"），成功时会话整体换成租户管理员、
 * 并记下发起人——顶栏提示与结束模拟都只认这一份。
 */
describe('tenant impersonation mock', () => {
  const impersonate = TENANT_API['POST /api/v1/tenants/:id/impersonate'] as (req: {
    params: { id: string };
  }) => unknown;

  let users: MockUser[];
  let roles: MockRole[];

  beforeEach(() => {
    users = USERS.map((user) => ({ ...user, roles: [...user.roles] }));
    roles = ROLES.map((role) => ({ ...role }));
  });

  afterEach(() => {
    setMockSessionUserId(null);
    USERS.splice(0, USERS.length, ...users);
    ROLES.splice(0, ROLES.length, ...roles);
  });

  function errorOf(action: () => unknown): MockException {
    try {
      action();
    } catch (error) {
      expect(error).toBeInstanceOf(MockException);
      return error as MockException;
    }
    throw new Error('expected the handler to reject');
  }

  function signIn(userId: string): void {
    setMockSessionUserId(userId);
    setMockSessionTenantKey('host');
  }

  it('rejects an anonymous caller with 401', () => {
    expect(errorOf(() => impersonate({ params: { id: 'tenant_acme' } })).status).toBe(401);
    expect(getMockImpersonator()).toBeNull();
  });

  it('rejects a user without the impersonation permission with 403 and keeps the session', () => {
    signIn('user_demo');

    expect(errorOf(() => impersonate({ params: { id: 'tenant_acme' } })).status).toBe(403);

    expect(getMockSessionUserId()).toBe('user_demo');
    expect(getMockSessionTenantKey()).toBe('host');
    expect(getMockImpersonator()).toBeNull();
  });

  it('rejects a missing tenant with 404 and a deactivated one with 403', () => {
    signIn('user_admin');

    const missing = errorOf(() => impersonate({ params: { id: 'tenant_missing' } }));
    expect(missing.status).toBe(404);
    expect(missing.error.code).toBe('Tenant:NotFound');

    const inactive = errorOf(() => impersonate({ params: { id: 'tenant_globex' } }));
    expect(inactive.status).toBe(403);
    expect(inactive.error.code).toBe('Tenant:NotActive');

    expect(getMockSessionTenantKey()).toBe('host');
    expect(getMockImpersonator()).toBeNull();
  });

  it('enters the tenant as its admin, records the impersonator and refuses nesting', () => {
    signIn('user_admin');

    impersonate({ params: { id: 'tenant_acme' } });

    expect(getMockSessionUserId()).toBe('user_admin');
    expect(getMockSessionTenantKey()).toBe('tenant_acme');
    expect(getMockImpersonator()).toEqual({
      userId: 'user_admin',
      name: 'Administrator',
      tenantKey: 'host',
    });

    const nested = errorOf(() => impersonate({ params: { id: 'tenant_acme' } }));
    expect(nested.status).toBe(409);
    expect(nested.error.code).toBe('Tenant:AlreadyImpersonating');
  });

  it('finds a renamed administrator by its built-in Admin role', () => {
    signIn('user_admin');
    USERS.find((user) => user.id === 'user_admin')!.username = 'renamed_admin';

    impersonate({ params: { id: 'tenant_acme' } });

    expect(getMockSessionUserId()).toBe('user_admin');
    expect(getMockSessionTenantKey()).toBe('tenant_acme');
  });

  it('selects the earliest active Admin member and skips the same-name nonmember', () => {
    signIn('user_admin');
    const caller = USERS.find((user) => user.id === 'user_admin')!;
    caller.roles = [];
    const candidates: MockUser[] = [
      {
        ...caller,
        id: 'disabled',
        username: 'disabled',
        roles: ['Admin'],
        isActive: false,
        creationTime: '2020-01-01T00:00:00Z',
      },
      {
        ...caller,
        id: 'newer',
        username: 'newer',
        roles: ['Admin'],
        creationTime: '2022-01-01T00:00:00Z',
      },
      {
        ...caller,
        id: 'earlier',
        username: 'earlier',
        roles: ['Admin'],
        creationTime: '2021-01-01T00:00:00Z',
      },
    ];
    USERS.push(...candidates);

    impersonate({ params: { id: 'tenant_acme' } });

    expect(getMockSessionUserId()).toBe('earlier');
  });

  it.each(['no-members', 'nonstatic-role'])(
    'rejects %s and preserves the host session',
    (reason) => {
      signIn('user_admin');
      if (reason === 'no-members') {
        for (const user of USERS) user.roles = [];
      } else {
        ROLES.find((role) => role.name === 'Admin')!.isStatic = false;
      }

      const error = errorOf(() => impersonate({ params: { id: 'tenant_acme' } }));

      expect(error.status).toBe(409);
      expect(error.error.code).toBe('Tenant:AdministratorNotFound');
      expect(getMockSessionUserId()).toBe('user_admin');
      expect(getMockSessionTenantKey()).toBe('host');
      expect(getMockImpersonator()).toBeNull();
    },
  );
});
//#endif
