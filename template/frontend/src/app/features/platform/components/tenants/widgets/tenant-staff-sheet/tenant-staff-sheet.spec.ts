//#if (TenantWorkspace && LocalIdentity)
import { Location } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  ActivatedRoute,
  convertToParamMap,
  ParamMap,
  provideRouter,
  Router,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
// prettier-ignore
import {
  BehaviorSubject,
  //#if (IncludeLocalization)
  of,
  //#endif
} from 'rxjs';
import { page } from 'vitest/browser';

import { ConfirmService } from '../../../../../../core/feedback/confirm-service';
//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { provideAppRouter } from '../../../../../../core/routing/router-config';
import { guardUnsavedDialogs } from '../../../../../../core/routing/unsaved-changes-service';
import { readRowMenu } from '../../../../../../shared/utils/row-menu.testing';
import { TenantStaffOutputDto } from '../../../../dtos/tenant-staff.dto';
import { TenantStaffSheet } from './tenant-staff-sheet';

const ROLES = [
  { id: 'admin', name: 'Admin', displayName: 'Administrator', isStatic: true },
  { id: 'support', name: 'support', displayName: 'Support', isStatic: false },
  { id: 'audit', name: 'audit', displayName: 'Auditor', isStatic: false },
];
const STAFF: TenantStaffOutputDto[] = [
  {
    homeUserId: 'home-1',
    memberId: 'member-1',
    username: 'alice',
    linkedUsername: 'platform.alice-old',
    displayName: 'Alice',
    isActive: true,
    creationTime: '2026-11-16T00:00:00Z',
    roles: ROLES,
  },
  {
    homeUserId: 'home-2',
    memberId: 'member-2',
    username: 'bob',
    linkedUsername: 'platform.bob',
    isActive: false,
    creationTime: '2026-11-17T00:00:00Z',
    roles: [ROLES[1]],
  },
];
const LABELS = ['Person', 'Linked account', 'Roles', 'Account status', 'Granted at'];

describe('TenantStaffSheet', () => {
  let fixture: ComponentFixture<TenantStaffSheet>;
  let http: HttpTestingController;
  let query: BehaviorSubject<ParamMap>;

  async function setup(tenantId = 'tenant-1'): Promise<void> {
    query = new BehaviorSubject(convertToParamMap({ staff: tenantId }));
    await TestBed.configureTestingModule({
      imports: [TenantStaffSheet],
      // prettier-ignore
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ConfirmService, useValue: { open: vi.fn().mockResolvedValue(false) } },
        {
          provide: ActivatedRoute,
          useValue: { queryParamMap: query, snapshot: { queryParamMap: query.value } },
        },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en'], {
          getTranslation: () =>
            of({
              common: { details: 'View details', loadFailed: "Couldn't load the list" },
              tenants: {
                staff: {
                  summary: '{{name}} · {{count}} granted',
                  person: 'Person',
                  linkedUsername: 'Linked account',
                  roles: 'Roles',
                  status: 'Account status',
                  creationTime: 'Granted at',
                  actions: 'Actions',
                  active: 'Enabled',
                  inactive: 'Disabled',
                  edit: 'Edit roles',
                  remove: 'Remove access',
                  grant: 'Grant access',
                },
              },
            }),
        }),
        //#endif
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(TenantStaffSheet);
    fixture.detectChanges();
  }

  async function flushLoad(
    staff: TenantStaffOutputDto[] = STAFF,
    tenantId = 'tenant-1',
  ): Promise<void> {
    http
      .expectOne(`/api/v1/tenants/${tenantId}`)
      .flush({ id: tenantId, name: 'acme', displayName: 'Acme Corp' });
    http.expectOne(`/api/v1/tenants/${tenantId}/staff`).flush(staff);
    http.expectOne(`/api/v1/tenants/${tenantId}/staff/roles`).flush(ROLES);
    await expect.poll(() => fixture.componentInstance.loading()).toBe(false);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const content = () => document.querySelector('hlm-sheet-content')!;
  const headers = () =>
    [...content().querySelectorAll('thead th')]
      .map((th) => th.textContent?.trim() ?? '')
      .filter((text) => text !== 'Actions');
  const displayed = (element: Element | null) =>
    !!element && getComputedStyle(element).display !== 'none';

  afterEach(() => {
    http.verify();
    fixture.destroy();
  });

  it('opens from the staff query only, loads no candidates and summarizes the full list', async () => {
    await setup();
    await flushLoad();
    http.expectNone((request) => request.url.endsWith('/candidates'));
    expect(content().querySelector('h2')?.classList).toContain('text-base');
    const summary = content().querySelector('[data-testid="staff-summary"]')!;
    expect(summary.classList).toContain('text-xs');
    expect(summary.textContent?.trim()).toBe('Acme Corp · 2 granted');

    // 抽屉 672px 放不下全部列：关联账号与授予时间收进展开详情，角色与状态留在行内
    expect(headers()).toEqual(['Person', 'Roles', 'Account status']);
    expect(fixture.componentInstance.hasCollapsedColumns()).toBe(true);
    const first = content().querySelector('tbody tr')!;
    expect(first.textContent).toContain('Alice');
    expect(first.textContent).toContain('alice');
    expect(first.querySelector('[data-testid="staff-linked-username"]')).toBeNull();
    const badges = [...first.querySelectorAll('app-readonly-list-popover [hlmBadge]')];
    expect(badges.map((badge) => badge.textContent?.trim())).toEqual([
      'Administrator',
      'Support',
      '+1',
    ]);
    expect(badges.every((badge) => badge.getAttribute('variant') === 'secondary')).toBe(true);
    expect(first.querySelector('[appStatusDot]')).not.toBeNull();

    fixture.componentInstance.search.set('platform.bob');
    fixture.detectChanges();
    expect(content().querySelectorAll('tbody tr')).toHaveLength(1);
    fixture.componentInstance.search.set('nobody');
    fixture.detectChanges();
    // 有人员但搜索无匹配：筛选无匹配态只给「清除筛选」，不给授予
    const clear = content().querySelector<HTMLButtonElement>(
      '[data-testid="staff-placeholder"] [data-testid="list-clear-filters"]',
    );
    expect(clear).not.toBeNull();
    expect(content().querySelectorAll('tbody button')).toHaveLength(1);
    // 全集条数不受搜索影响
    expect(summary.textContent?.trim()).toBe('Acme Corp · 2 granted');
    clear!.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.search()).toBe('');
    expect(content().querySelectorAll('tbody tr')).toHaveLength(2);

    query.next(convertToParamMap({}));
    TestBed.tick();
    expect(fixture.componentInstance.tenantId()).toBeNull();
  });

  it('starts every opening unfiltered, even for the same tenant', async () => {
    await setup();
    await flushLoad();
    fixture.componentInstance.search.set('bob');

    query.next(convertToParamMap({}));
    TestBed.tick();
    query.next(convertToParamMap({ staff: 'tenant-1' }));
    TestBed.tick();
    await flushLoad();

    expect(fixture.componentInstance.search()).toBe('');
    expect(content().querySelectorAll('tbody tr')).toHaveLength(2);
  });

  // 两项操作（≤3）：≥sm 平铺，移除访问保持破坏性样式；<sm 收进「…」，移除在分隔线之后
  it('tiles both row actions from sm and folds them into a menu with removal after a separator', async () => {
    await setup();
    await flushLoad();
    const row = () => content().querySelector('tbody tr')!;
    const edit = row().querySelector('[data-testid="staff-edit"]')!;
    const remove = row().querySelector('[data-testid="staff-remove"]')!;
    const trigger = () => row().querySelector<HTMLButtonElement>('[data-testid="staff-menu"]')!;
    const settle = () => fixture.whenStable();
    expect(displayed(edit)).toBe(true);
    expect(displayed(remove)).toBe(true);
    expect(displayed(trigger())).toBe(false);
    expect(edit.getAttribute('aria-label')).toBe('Edit roles - Alice');
    expect(remove.getAttribute('aria-label')).toBe('Remove access - Alice');
    expect(remove.classList).toContain('text-destructive');

    await page.viewport(390, 844);
    onTestFinished(() => page.viewport(1280, 800));
    await expect.poll(() => fixture.componentInstance.hasCollapsedColumns()).toBe(true);
    fixture.detectChanges();
    expect(displayed(row().querySelector('[data-testid="staff-edit"]'))).toBe(false);
    expect(displayed(row().querySelector('[data-testid="staff-remove"]'))).toBe(false);
    expect(displayed(trigger())).toBe(true);
    expect(trigger().getAttribute('aria-label')).toBe('Actions - Alice');
    expect(await readRowMenu(trigger(), settle)).toEqual(['lucidePencil', '|', '!lucideUserMinus']);

    // 被收起的列在行展开里用 8rem 标签列的 dl 补出，标签与表头同源
    row().querySelector<HTMLButtonElement>('button[aria-expanded]')!.click();
    fixture.detectChanges();
    const detail = content().querySelector('[data-testid="staff-detail"]')!;
    expect(detail.classList).toContain('grid-cols-[8rem_minmax(0,1fr)]');
    expect([...detail.querySelectorAll('dt')].map((dt) => dt.textContent?.trim())).toEqual(
      LABELS.slice(1).filter((label) => !headers().includes(label)),
    );
    expect(detail.querySelector('[data-detail-column="linkedUsername"]')?.textContent).toContain(
      'platform.alice-old',
    );
  });

  it('offers grant access from the empty state and retries a failed first load', async () => {
    await setup();
    await flushLoad([]);
    const empty = content().querySelector('[data-testid="staff-placeholder"]')!;
    expect(empty.querySelector('[hlmEmptyTitle]')).not.toBeNull();
    expect(empty.querySelector('[hlmEmptyDescription]')).not.toBeNull();
    empty.querySelector<HTMLButtonElement>('[hlmEmptyContent] button')!.click();
    expect(fixture.componentInstance.dialogOpen()).toBe(true);
    expect(fixture.componentInstance.editing()).toBeNull();
    fixture.componentInstance.dialogOpen.set(false);

    query.next(convertToParamMap({ staff: 'tenant-2' }));
    fixture.detectChanges();
    http
      .expectOne('/api/v1/tenants/tenant-2')
      .flush({ title: 'Down' }, { status: 503, statusText: 'Unavailable' });
    http.expectOne('/api/v1/tenants/tenant-2/staff').flush([]);
    http.expectOne('/api/v1/tenants/tenant-2/staff/roles').flush([]);
    await expect.poll(() => fixture.componentInstance.error()).not.toBeNull();
    fixture.detectChanges();
    const error = content().querySelector('[data-testid="staff-placeholder"]')!;
    expect(error.querySelector('[role="alert"]')).not.toBeNull();
    error.querySelector<HTMLButtonElement>('[hlmEmptyContent] button')!.click();
    await flushLoad(STAFF, 'tenant-2');
    expect(content().querySelector('[data-testid="staff-placeholder"]')).toBeNull();
    expect(content().querySelectorAll('tbody tr').length).toBeGreaterThan(0);
  });

  it('keeps rows and the grant entry while reloading after a save and only marks the list busy', async () => {
    await setup();
    await flushLoad();
    fixture.componentInstance.openGrant(STAFF[1]);
    expect(fixture.componentInstance.editing()).toEqual(STAFF[1]);
    expect(fixture.componentInstance.grantedIds()).toEqual(new Set(['home-1', 'home-2']));

    fixture.componentInstance.onSaved();
    fixture.detectChanges();
    expect(fixture.componentInstance.dialogOpen()).toBe(false);
    expect(content().querySelector('tbody')?.classList).toContain('opacity-50');
    expect(content().querySelector('tbody')?.textContent).toContain('Alice');
    expect(content().querySelector('[aria-busy="true"]')).not.toBeNull();
    expect(
      content().querySelector<HTMLButtonElement>('[data-testid="staff-grant"]')!.disabled,
    ).toBe(false);
    await flushLoad([STAFF[0]]);
    expect(content().querySelector('tbody')?.classList).not.toContain('opacity-50');
    expect(content().querySelector('[data-testid="staff-summary"]')?.textContent?.trim()).toBe(
      'Acme Corp · 1 granted',
    );
  });

  it('clears rows and the summary when reloading fails and retries in place', async () => {
    await setup();
    await flushLoad();
    fixture.componentInstance.onSaved();
    fixture.detectChanges();
    http
      .expectOne('/api/v1/tenants/tenant-1')
      .flush({ title: 'Down' }, { status: 503, statusText: 'Unavailable' });
    http.expectOne('/api/v1/tenants/tenant-1/staff').flush(STAFF);
    http.expectOne('/api/v1/tenants/tenant-1/staff/roles').flush([]);
    await expect.poll(() => fixture.componentInstance.error()).not.toBeNull();
    fixture.detectChanges();

    expect(content().querySelector('tbody')?.textContent).not.toContain('Alice');
    expect(content().querySelector('[data-testid="staff-summary"]')?.textContent?.trim()).toBe('');
    const grant = () => content().querySelector<HTMLButtonElement>('[data-testid="staff-grant"]')!;
    // 角色等依赖已清空，授权表单无法提交：读取失败时禁用入口
    expect(grant().disabled).toBe(true);
    const error = content().querySelector('[data-testid="staff-placeholder"]')!;
    expect(error.querySelector('[role="alert"]')).not.toBeNull();
    error.querySelector<HTMLButtonElement>('[hlmEmptyContent] button')!.click();
    await flushLoad();
    expect(content().querySelector('tbody')?.textContent).toContain('Alice');
    expect(grant().disabled).toBe(false);
  });

  // 抽屉由地址参数控制、编辑弹窗叠在上面：抽屉先随后退关掉的话，弹窗会丢掉保存用的租户标识
  it('keeps the sheet and the edited roles when going back is refused, then closes both', async () => {
    const confirm = vi.fn().mockResolvedValue(false);
    await TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        provideAppRouter([{ path: 'tenants', component: TenantStaffSheet, ...guardUnsavedDialogs }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ConfirmService, useValue: { open: confirm } },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    const location = TestBed.inject(Location);
    const initialUrl = location.path(true);
    const router = TestBed.inject(Router);
    const harness = await RouterTestingHarness.create();
    fixture = harness.fixture as unknown as ComponentFixture<TenantStaffSheet>;
    router.initialNavigation();
    await harness.navigateByUrl('/tenants?page=1', TenantStaffSheet);
    const sheet = await harness.navigateByUrl('/tenants?staff=tenant-1', TenantStaffSheet);
    http.expectOne('/api/v1/tenants/tenant-1').flush({ id: 'tenant-1', name: 'acme' });
    http.expectOne('/api/v1/tenants/tenant-1/staff').flush(STAFF);
    http.expectOne('/api/v1/tenants/tenant-1/staff/roles').flush(ROLES);
    await expect.poll(() => sheet.loading()).toBe(false);
    sheet.editing.set(STAFF[1]);
    sheet.dialogOpen.set(true);
    const role = () => document.querySelector<HTMLElement>('#tenant-staff-role-audit')!;
    await expect.poll(role).not.toBeNull();
    role().click();
    await expect.poll(() => role().getAttribute('aria-checked')).toBe('true');

    location.back();
    await expect.poll(() => confirm.mock.calls.length).toBe(1);
    await expect.poll(() => location.path()).toBe('/tenants?staff=tenant-1');
    expect(sheet.tenantId()).toBe('tenant-1');
    expect(content()).not.toBeNull();
    expect(role().getAttribute('aria-checked')).toBe('true');

    confirm.mockResolvedValue(true);
    location.back();
    await expect.poll(() => document.querySelector('[role="dialog"]')).toBeNull();
    await harness.fixture.whenStable();
    expect(confirm).toHaveBeenCalledTimes(2);
    expect(sheet.dialogOpen()).toBe(false);
    // 只退一条历史：抽屉关闭时没有再导航一次
    expect(location.path()).toBe('/tenants?page=1');
    location.replaceState(initialUrl);
  });
});
//#endif
