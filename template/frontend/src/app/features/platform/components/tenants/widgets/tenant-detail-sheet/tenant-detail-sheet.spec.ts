import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, Subject, throwError } from 'rxjs';
import { userEvent } from 'vitest/browser';

import { acceptConfirmAction } from '../../../../../../core/feedback/confirm-action.testing';
import { ConfirmService } from '../../../../../../core/feedback/confirm-service';
//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import {
  renderSubmission,
  rejectedField,
} from '../../../../../../core/validation/form-submission.testing';
import { setCoarsePointer } from '../../../../../../shared/utils/coarse-pointer.testing';
import { TenantConnectionDto } from '../../../../dtos/tenant-connection.dto';
import { TenantOutputDto } from '../../../../dtos/tenant.dto';
import { TenantConnectionService } from '../../../../services/tenant-connection-service';
import { TenantDetailSheet } from './tenant-detail-sheet';

import type { Mock, MockedObject } from 'vitest';

/**
 * 连接段的用例钉住：换租户或关闭时取消慢查询、空列表显式说明不分库、`expectedVersion`
 * 首次登记传 null 而修改传读到的版本、连接串从不预填。断言落在渲染结果与请求参数上。
 */
describe('TenantDetailSheet', () => {
  let fixture: ComponentFixture<TenantDetailSheet>;
  let component: TenantDetailSheet;
  let pending: Map<string, Subject<TenantConnectionDto[]>>;
  let requested: string[];
  let setConnection: Mock;
  let removeConnection: Mock;
  let confirm: Pick<MockedObject<ConfirmService>, 'open'>;

  function tenant(id: string, name: string): TenantOutputDto {
    return {
      id,
      name,
      displayName: name.toUpperCase(),
      isActive: true,
      creationTime: '2026-01-15T12:00:00Z',
      siteHosts: [],
      loginEmailDomains: [],
    };
  }

  function connectionOf(tenantId: string, name: string, version = 1): TenantConnectionDto {
    return { tenantId, name, version };
  }

  async function setUp(): Promise<void> {
    pending = new Map();
    requested = [];
    setConnection = vi
      .fn()
      .mockName('setConnection')
      .mockReturnValue(of(connectionOf('t-a', 'billing')));
    removeConnection = vi.fn().mockName('removeConnection').mockReturnValue(of(undefined));

    confirm = {
      open: vi.fn().mockName('ConfirmService.open'),
    };
    confirm.open.mockImplementation(acceptConfirmAction);

    TestBed.configureTestingModule({
      imports: [TenantDetailSheet],
      providers: [
        provideZonelessChangeDetection(),
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
        { provide: ConfirmService, useValue: confirm },
        {
          provide: TenantConnectionService,
          useValue: {
            // 每个租户一个 Subject：用例自己决定谁先返回，才能造出乱序
            getConnections: (id: string): Observable<TenantConnectionDto[]> => {
              requested.push(id);
              const subject = new Subject<TenantConnectionDto[]>();
              pending.set(id, subject);
              return subject;
            },
            setConnection,
            removeConnection,
          },
        },
      ],
    });

    fixture = TestBed.createComponent(TenantDetailSheet);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('canManage', true);
    await fixture.whenStable();
  }

  async function open(target: TenantOutputDto): Promise<void> {
    fixture.componentRef.setInput('tenant', target);
    fixture.componentRef.setInput('open', true);
    await fixture.whenStable();
  }

  async function close(): Promise<void> {
    fixture.componentRef.setInput('open', false);
    await fixture.whenStable();
  }

  // 抽屉内容经 *hlmSheetPortal 渲染到 CDK 浮层里，不在组件宿主元素内——
  // 断言得看 document，否则永远拿到空串（那会让所有断言都"通过"成假的）。
  const dialogHost = () => document.querySelector('[role="dialog"]') as HTMLElement | null;
  const text = () => dialogHost()?.textContent ?? '';
  /** 某个键在界面上的文案：用例词条为空时就是键名，不含本地化时取组件自带的英文表。 */
  //#if (IncludeLocalization)
  const label = (key: string) => key;
  //#else
  const label = (key: string) => component['t'](key);
  //#endif
  const connectionStringField = () =>
    document.getElementById('tenant-connection-string') as HTMLInputElement | null;

  async function resolve(tenantId: string, connections: TenantConnectionDto[]): Promise<void> {
    const subject = pending.get(tenantId);
    subject?.next(connections);
    subject?.complete();
    await fixture.whenStable();
  }

  /** 打开某个租户并把它的连接列表交付到位。 */
  async function openWith(
    target: TenantOutputDto,
    connections: TenantConnectionDto[],
  ): Promise<void> {
    await open(target);
    await resolve(target.id, connections);
  }

  // 身份节列出两组域名；没登记的一组写明「未设置」，不能空着让人以为没加载出来
  it('lists both domain groups in the identity section and marks an empty one as not set', async () => {
    await setUp();
    await openWith(
      { ...tenant('t-a', 'acme'), loginEmailDomains: ['acme.example', 'group.example'] },
      [],
    );
    const group = (testId: string) =>
      Array.from(dialogHost()!.querySelector(`[data-testid="${testId}"]`)!.children).map((item) =>
        item.textContent!.trim(),
      );

    expect(group('tenant-detail-login-email-domains')).toEqual(['acme.example', 'group.example']);
    expect(group('tenant-detail-site-hosts')).toEqual([label('tenants.domainsEmpty')]);
  });

  it('ignores a slow response for the previous tenant after switching to another tenant', async () => {
    await setUp();
    const acme = tenant('t-a', 'acme');
    const globex = tenant('t-b', 'globex');

    await open(acme);
    await close();
    await open(globex);

    expect(requested).toEqual(['t-a', 't-b']);

    // globex 先回来，acme 迟到。发完要 complete，否则界面一直停在加载态。
    await resolve('t-b', [connectionOf('t-b', 'globex-billing')]);
    await resolve('t-a', [connectionOf('t-a', 'acme-legacy')]);

    expect(text()).toContain('globex-billing');
    // 取消掉的那次请求不该再写回界面，否则 globex 的身份信息会配上 acme 的连接列表
    expect(text()).not.toContain('acme-legacy');
  });

  // 首次加载：行骨架占住连接列表的位置，不放裸 spinner；交付后骨架让位给列表
  it('shows row skeletons in place of the connection list until it arrives', async () => {
    await setUp();
    await open(tenant('t-a', 'acme'));

    expect(
      dialogHost()!.querySelector('[data-testid="tenant-connections-loading"]'),
    ).not.toBeNull();
    expect(
      dialogHost()!.querySelector('[data-testid="tenant-detail-body"] hlm-spinner'),
    ).toBeNull();

    await resolve('t-a', []);
    expect(dialogHost()!.querySelector('[data-testid="tenant-connections-loading"]')).toBeNull();
    expect(text()).toContain(label('tenants.connectionsEmpty'));
  });

  // 骨架按连接列表的结构占位：同一个单层边框列表、右侧有两个按钮位，行高与交付后的连接行一致
  async function expectSkeletonMatchesRow(): Promise<void> {
    await setUp();
    await open(tenant('t-a', 'acme'));
    const list = dialogHost()!.querySelector<HTMLElement>(
      '[data-testid="tenant-connections-loading"] [aria-hidden="true"]',
    )!;
    expect(list.classList).toContain('border');
    // 列表分隔线挂在除末行外各行的下边，拿末行与交付后的唯一一行比
    const skeleton = list.lastElementChild as HTMLElement;
    expect(skeleton.lastElementChild!.querySelectorAll('[hlmSkeleton]')).toHaveLength(2);
    const skeletonHeight = skeleton.offsetHeight;

    await resolve('t-a', [connectionOf('t-a', 'default')]);
    const row = dialogHost()!.querySelector<HTMLElement>(
      '[data-testid="tenant-connections"] > li',
    )!;
    expect(row.offsetHeight).toBe(skeletonHeight);
  }

  // 触屏下行内按钮升到 44px，骨架的按钮位要跟着升，否则加载完每行变高
  it.each([false, true])(
    'shapes the connection skeleton like a registered connection row (coarse pointer: %s)',
    async (coarse) => {
      await setCoarsePointer(coarse);
      try {
        await expectSkeletonMatchesRow();
      } finally {
        await setCoarsePointer(false);
      }
    },
  );

  // 写后重取：已列出的连接保留、淡化并标忙，不换回骨架
  it('keeps the listed connections busy while they are refetched after a write', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'default', 3);
    await openWith(tenant('t-a', 'acme'), [existing]);

    await component.removeConnection(existing);
    await fixture.whenStable();

    expect(requested).toEqual(['t-a', 't-a']);
    expect(dialogHost()!.querySelector('[data-testid="tenant-connections-loading"]')).toBeNull();
    expect(
      dialogHost()!.querySelector('[data-testid="tenant-connections"]')!.getAttribute('aria-busy'),
    ).toBe('true');
    expect(dialogHost()!.querySelector('[data-testid="tenant-connections"]')!.classList).toContain(
      'opacity-50',
    );
    expect(text()).toContain('default');

    await resolve('t-a', []);
    expect(text()).toContain(label('tenants.connectionsEmpty'));
    expect(
      dialogHost()!.querySelector('[data-testid="tenant-connections"]')!.hasAttribute('aria-busy'),
    ).toBe(false);
  });

  // 重取失败：清空已列出的连接，就地说明原因并给重试
  it('clears the listed connections and retries in place when a refetch fails', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'default', 3);
    await openWith(tenant('t-a', 'acme'), [existing]);
    await component.removeConnection(existing);
    await fixture.whenStable();
    expect(requested).toEqual(['t-a', 't-a']);
    pending.get('t-a')!.error(new Error('Connections unavailable'));
    await fixture.whenStable();

    expect(text()).toContain('Connections unavailable');
    expect(dialogHost()!.querySelector('[data-testid="tenant-connections"]')).toBeNull();

    dialogHost()!
      .querySelector<HTMLButtonElement>('[data-testid="tenant-connections-retry"]')!
      .click();
    await fixture.whenStable();
    expect(requested).toHaveLength(3);
    expect(text()).not.toContain('Connections unavailable');
    expect(
      dialogHost()!.querySelector('[data-testid="tenant-connections-loading"]'),
    ).not.toBeNull();

    await resolve('t-a', []);
    expect(text()).toContain(label('tenants.connectionsEmpty'));
  });

  // 首次读取失败后重试：错误先撤下，期间只有骨架
  it('retries a failed first load in place and shows the skeleton meanwhile', async () => {
    await setUp();
    await open(tenant('t-a', 'acme'));
    pending.get('t-a')!.error(new Error('Connections unavailable'));
    await fixture.whenStable();
    expect(text()).toContain('Connections unavailable');

    dialogHost()!
      .querySelector<HTMLButtonElement>('[data-testid="tenant-connections-retry"]')!
      .click();
    await fixture.whenStable();

    expect(text()).not.toContain('Connections unavailable');
    expect(
      dialogHost()!.querySelector('[data-testid="tenant-connections-loading"]'),
    ).not.toBeNull();
    await resolve('t-a', [connectionOf('t-a', 'default')]);
    expect(text()).toContain('default');
  });

  // 一条登记都没有就是"不单独分库"这一档。这句话是界面上唯一能看出当前状态的东西：
  // 没有它，"故意不分库"与"漏登记"就长得一模一样。
  it('states explicitly that the tenant has no separate database when the list is empty', async () => {
    await setUp();

    await openWith(tenant('t-a', 'acme'), []);

    expect(text()).toContain(label('tenants.connectionsEmpty'));
  });

  it('lists registered connections by name and version without showing connection strings', async () => {
    await setUp();

    await openWith(tenant('t-a', 'acme'), [
      connectionOf('t-a', 'default', 3),
      connectionOf('t-a', 'billing', 1),
    ]);

    expect(text()).toContain('default');
    expect(text()).toContain('billing');
    expect(text()).toContain(label('tenants.fieldConnectionVersion'));
    expect(text()).not.toContain(label('tenants.connectionsEmpty'));
    expect(text()).not.toMatch(/Host=|Password=|User ID=/i);
  });

  it('add connection: normalizes the name to lowercase and sends a null expected version on first registration', async () => {
    await setUp();
    await openWith(tenant('t-a', 'acme'), []);

    component.startAdd();
    // 填 Billing 也放行：后端按小写归一化存取，两种写法命中同一条
    component.connectionForm.name().value.set('Billing');
    component.connectionForm.connectionString().value.set('Host=db;Password=spec');
    await fixture.whenStable();

    component.submitEditor();

    expect(setConnection).toHaveBeenCalledWith('t-a', 'billing', {
      expectedVersion: null,
      connectionString: 'Host=db;Password=spec',
    });
  });

  it('change connection string: keeps the name, sends the version read, and never prefills the input', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'billing', 5);
    await openWith(tenant('t-a', 'acme'), [existing]);

    component.startEdit(existing);
    await fixture.whenStable();

    // 连接串加密存储、接口从不返回，预填一个占位值只会被原样提交回去覆盖真值
    expect(connectionStringField()?.value).toBe('');
    expect(connectionStringField()?.type).toBe('password');

    component.connectionForm.connectionString().value.set('Host=db;Password=rotated');
    await fixture.whenStable();
    component.submitEditor();

    // 版本传错（比如照搬 null）后端会按"忘了带版本"拒绝，或者让后写者盖掉别人的改动
    expect(setConnection).toHaveBeenCalledWith('t-a', 'billing', {
      expectedVersion: 5,
      connectionString: 'Host=db;Password=rotated',
    });
  });

  // PUT 是整串覆盖，后端没有"不传即保留原值"这一档：留空静默不提交会让人以为已经保存
  it('marks the form invalid and does not submit when the connection string is empty', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'billing', 5);
    await openWith(tenant('t-a', 'acme'), [existing]);

    component.startEdit(existing);
    await fixture.whenStable();

    expect(component.connectionForm().invalid()).toBe(true);
    component.submitEditor();

    expect(setConnection).not.toHaveBeenCalled();
  });

  it('marks the form invalid and does not submit when the connection name is malformed', async () => {
    await setUp();
    await openWith(tenant('t-a', 'acme'), []);

    component.startAdd();
    component.connectionForm.name().value.set('billing db!');
    component.connectionForm.connectionString().value.set('Host=db;Password=spec');
    await fixture.whenStable();

    expect(component.connectionForm().invalid()).toBe(true);
    expect(
      component.connectionForm
        .name()
        .errors()
        .map((error) => error.kind),
    ).toContain('connectionNamePattern');
    component.submitEditor();

    expect(setConnection).not.toHaveBeenCalled();
  });

  // 同名再"添加"一次会被后端按版本冲突拒掉，在提交前就说清楚该走"改连接串"
  it('marks the form invalid and does not submit when the connection name is already registered', async () => {
    await setUp();
    await openWith(tenant('t-a', 'acme'), [connectionOf('t-a', 'billing', 2)]);

    component.startAdd();
    component.connectionForm.name().value.set('BILLING');
    component.connectionForm.connectionString().value.set('Host=db;Password=spec');
    await fixture.whenStable();

    expect(component.connectionForm().invalid()).toBe(true);
    expect(
      component.connectionForm
        .name()
        .errors()
        .map((error) => error.kind),
    ).toContain('connectionNameTaken');
    component.submitEditor();

    expect(setConnection).not.toHaveBeenCalled();
  });

  it('confirms before deleting a connection, then sends the version read', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'billing', 7);
    await openWith(tenant('t-a', 'acme'), [existing]);

    await component.removeConnection(existing);

    expect(confirm.open).toHaveBeenCalled();
    expect(removeConnection).toHaveBeenCalledWith('t-a', 'billing', 7);
  });

  it('keeps connection deletion errors in the confirmation without parent duplication', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'billing', 7);
    await openWith(tenant('t-a', 'acme'), [existing]);
    removeConnection.mockReturnValue(throwError(() => new Error('Conflict')));
    await component.removeConnection(existing);
    expect(removeConnection).toHaveBeenCalledOnce();
    await fixture.whenStable();
    expect(document.querySelector('[role="dialog"] [role="alert"]')).toBeNull();
  });

  it('does not send a request when the delete confirmation is cancelled', async () => {
    await setUp();
    const existing = connectionOf('t-a', 'billing', 7);
    await openWith(tenant('t-a', 'acme'), [existing]);
    confirm.open.mockResolvedValue(false);

    await component.removeConnection(existing);

    expect(removeConnection).not.toHaveBeenCalled();
  });

  it('cancels the in-flight connection query on close without leaving the loading state behind', async () => {
    await setUp();
    await open(tenant('t-a', 'acme'));

    const subject = pending.get('t-a')!;
    expect(subject.observed).toBe(true);

    await close();

    expect(subject.observed).toBe(false);
  });

  // 连续两次编辑同一个租户：第二次也必须发出事件。
  // 用 model 表达这个动作时，第二次 set 拿到同一个对象引用，signal 判等后静默不发。
  it('emits the event on each of two consecutive edit clicks for the same tenant', async () => {
    await setUp();
    const acme = tenant('t-a', 'acme');
    const seen: TenantOutputDto[] = [];
    component.edit.subscribe((value) => seen.push(value));

    await open(acme);
    component.onEdit();
    await fixture.whenStable();

    await open(acme);
    component.onEdit();
    await fixture.whenStable();

    expect(seen.length).toBe(2);
    expect(seen[1]).toBe(acme);
  });

  // 连接接口要求 App.Tenants.Update：没有这个权限就别发那些必然 403 的请求，
  // 也别渲染一个点不动的编辑按钮。
  it('does not request the connection list or render the edit button without update permission', async () => {
    await setUp();
    fixture.componentRef.setInput('canManage', false);
    await open(tenant('t-a', 'acme'));

    expect(requested).toEqual([]);
    // 连接段与编辑按钮都不该出现（自带的关闭按钮不算）
    expect(text()).not.toContain(label('tenants.detailSectionConnections'));
    const labels = [...(dialogHost()?.querySelectorAll('button') ?? [])].map((button) =>
      (button.textContent ?? '').trim(),
    );
    expect(labels).not.toContain(label('common.edit'));
    expect(labels).toContain(label('common.close'));
  });
  it('locks connection deletion before confirmation and restores it on cancellation', async () => {
    await setUp();
    const target = tenant('t-a', 'a');
    await open(target);
    await resolve(target.id, [connectionOf(target.id, 'billing')]);
    let answer!: (value: boolean) => void;
    confirm.open.mockReturnValue(new Promise<boolean>((done) => (answer = done)));
    const pending = component.removeConnection(connectionOf(target.id, 'billing'));
    const duplicate = component.removeConnection(connectionOf(target.id, 'billing'));
    fixture.detectChanges();
    const button = Array.from(
      document.querySelectorAll<HTMLButtonElement>('.cdk-overlay-container button'),
    ).find((item) => /delete/i.test(item.textContent ?? ''))!;
    try {
      expect(confirm.open).toHaveBeenCalledOnce();
      expect(button.disabled).toBe(false);
      expect(button.querySelector('hlm-spinner')).toBeNull();
    } finally {
      answer(false);
      await Promise.all([pending, duplicate]);
    }
    fixture.detectChanges();
    expect(button.disabled).toBe(false);
  });

  it('review R1 enters one connection request and retains the editor after failure', async () => {
    await setUp();
    await openWith(tenant('t-a', 'acme'), []);
    component.startAdd();
    await fixture.whenStable();
    const response = new Subject<TenantConnectionDto>();
    setConnection.mockReturnValue(response);
    await userEvent.fill(document.getElementById('tenant-connection-name')!, '  billing  ');
    await userEvent.fill(connectionStringField()!, ' raw connection string ');
    await userEvent.keyboard('{Enter}');
    await fixture.whenStable();
    expect(setConnection).toHaveBeenCalledExactlyOnceWith('t-a', 'billing', {
      expectedVersion: null,
      connectionString: ' raw connection string ',
    });
    expect(component.connectionForm().submitting()).toBe(true);
    await userEvent.keyboard('{Enter}');
    expect(setConnection).toHaveBeenCalledOnce();
    response.error(rejectedField('ConnectionString'));
    await renderSubmission(fixture, () => undefined);
    expect(connectionStringField()!.value).toBe(' raw connection string ');
    expect(document.activeElement).toBe(connectionStringField());
    expect(component.connectionForm().submitting()).toBe(false);
    expect(document.body.textContent).toContain('Server rejected this field');
  });
  it('review R1 confirms abandoning a dirty connection and preserves it when declined', async () => {
    await setUp();
    await openWith(tenant('t-a', 'acme'), []);
    component.startAdd();
    await fixture.whenStable();
    await userEvent.fill(document.getElementById('tenant-connection-name')!, 'billing');
    confirm.open.mockResolvedValueOnce(false);
    document
      .querySelector<HTMLElement>('hlm-sheet-content')!
      .dispatchEvent(
        new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }),
      );
    await fixture.whenStable();
    expect(confirm.open).toHaveBeenCalledOnce();
    expect(component.open()).toBe(true);
    expect(document.getElementById('tenant-connection-name')).not.toBeNull();
  });
  // 查看一条记录用抽屉：头部是名称、状态与可复制的租户 ID，摘要在字段面板里，连接是单层边框列表
  it('opens as a sheet with a header, a summary field panel and a single-bordered connection list', async () => {
    await setUp();
    await openWith(tenant('t-a', 'acme'), [
      connectionOf('t-a', 'default', 3),
      connectionOf('t-a', 'billing', 1),
    ]);

    const host = dialogHost()!;
    expect(host.querySelector('[data-slot="sheet-content"]')).not.toBeNull();
    expect(host.querySelector('[data-slot="dialog-content"]')).toBeNull();
    expect(host.querySelector('[hlmSheetTitle]')?.textContent?.trim()).toBe('ACME');
    expect(host.querySelector('[data-testid="tenant-detail-status"]')?.textContent?.trim()).toBe(
      label('tenants.active'),
    );
    const meta = host.querySelector('[data-testid="tenant-detail-meta"]')!;
    expect(meta.querySelector('app-copyable-id')?.textContent).toContain('t-a');
    expect(meta.querySelector('button')?.getAttribute('aria-label')).toBe(label('tenants.copyId'));

    const summary = host.querySelector('[data-testid="tenant-detail-summary"]')!;
    expect(summary.classList).toContain('field-panel');
    expect(summary.textContent).toContain('acme');
    // 没有描述的字段写「-」
    expect(summary.textContent).toContain('-');

    const connections = host.querySelector('[data-testid="tenant-connections"]')!;
    expect(connections.tagName).toBe('UL');
    expect(connections.classList).toContain('border');
    const rows = connections.querySelectorAll(':scope > li');
    expect(rows).toHaveLength(2);
    expect(getComputedStyle(rows[0]).borderBottomWidth).toBe('1px');
    expect(getComputedStyle(rows[0]).borderBottomColor).toBe(
      getComputedStyle(connections).borderColor,
    );
    expect(getComputedStyle(rows[1]).borderBottomWidth).toBe('0px');
    expect(connections.querySelectorAll('[data-slot="item-title"]')).toHaveLength(2);
    expect(connections.querySelectorAll('[data-slot="item-description"]')).toHaveLength(2);
    expect(connections.querySelectorAll('[data-slot="item-actions"] button')).toHaveLength(4);
    // 行本身不再各带边框（按钮自带的描边不算）
    expect(connections.querySelector('li.border, div.border')).toBeNull();
    // 分区标题在块外，不画线，也不用大写小字
    for (const heading of Array.from(host.querySelectorAll('section h3'))) {
      expect(heading.classList).not.toContain('uppercase');
      expect(heading.closest('.border-b')).toBeNull();
    }
  });
});
