import { PlatformLocation } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { MockPlatformLocation } from '@angular/common/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif
import { toast } from '@spartan-ng/brain/sonner';
import { BrnToggleGroupItem } from '@spartan-ng/brain/toggle-group';
import { of, Subject, throwError } from 'rxjs';
import { page } from 'vitest/browser';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../core/i18n/transloco.testing';
//#endif
import { AccountPreferencesService } from '../../../../core/services/account-preferences-service';
import { AuthService } from '../../../../core/services/auth-service';
import { AuthorizationService } from '../../../../core/services/authorization-service';
import { PERMISSIONS } from '../../../../shared/constants/permission.constants';
import { formatAppDate } from '../../../../shared/pipes/app-date-pipe';
import * as Dto from '../../dtos/distributed-event.dto';
import { DistributedEventService } from '../../services/distributed-event-service';
import { DistributedEvents } from './distributed-events';
import { DistributedEventRecordSheet } from './widgets/distributed-event-record-sheet/distributed-event-record-sheet';
import {
  DistributedEventRecoveryConfirmService,
  DistributedEventRecoveryOptions,
} from './widgets/distributed-event-recovery-confirm/distributed-event-recovery-confirm';

const OUTBOX: Dto.DistributedEventOutboxOutputDto = {
  id: '9007199254740993',
  eventId: 'event-1',
  eventName: 'order.paid',
  status: 'deadLettered',
  attemptCount: 8,
  redeliverCount: 0,
  occurredAt: '2026-01-01T00:00:00Z',
  creationTime: '2026-01-01T00:00:01Z',
  lastModificationTime: '2026-01-02T00:00:00Z',
};
const STATUS: Dto.DistributedEventStatusOutputDto = {
  pendingOutbox: 0,
  pendingInbox: 0,
  deadLettered: 1,
  failedInbox: 0,
  pendingRejections: 0,
  sentLast24Hours: 0,
  processedLast24Hours: 0,
  transportStatus: 'healthy',
  payloadEnabled: true,
  transportName: 'RabbitMQ',
  testEventEnabled: true,
};

/** 权限裁剪、URL 状态、按需载荷与筛选恢复；事务审计由后端验证。 */
describe('DistributedEvents page', () => {
  let fixture: ComponentFixture<DistributedEvents>;
  let component: DistributedEvents;
  let router: Router;
  let service: ReturnType<typeof mockService>;
  let confirm: { open: ReturnType<typeof vi.fn> };

  function mockService() {
    return {
      getStatus: vi.fn().mockReturnValue(of(STATUS)),
      getCatalog: vi.fn().mockReturnValue(of([])),
      getOutboxList: vi.fn().mockReturnValue(of({ items: [OUTBOX], totalCount: 1200 })),
      getInboxList: vi.fn().mockReturnValue(of({ items: [], totalCount: 0 })),
      getRejectionList: vi.fn().mockReturnValue(of({ items: [], totalCount: 0 })),
      getOutbox: vi.fn().mockReturnValue(of({ record: OUTBOX, headers: {} })),
      getInbox: vi.fn().mockReturnValue(of(null)),
      getRejection: vi.fn().mockReturnValue(of(null)),
      getOutboxPayload: vi.fn().mockReturnValue(of({ payload: '{}' })),
      getInboxPayload: vi.fn().mockReturnValue(of({ payload: '{}' })),
      getRejectionPayload: vi.fn().mockReturnValue(of({ rawBody: '' })),
      redeliver: vi
        .fn()
        .mockReturnValue(of({ affectedCount: 1200, deferredCount: 0, skipped: [] })),
      replay: vi.fn().mockReturnValue(of({ affectedCount: 1, deferredCount: 0, skipped: [] })),
      redecode: vi.fn(),
      discard: vi.fn(),
      sendTestEvent: vi.fn().mockReturnValue(of({ eventId: 'test-event' })),
    };
  }

  async function setup(
    manage = false,
    tenantId: string | null = null,
    query: Record<string, string> = {},
    stub = mockService(),
  ) {
    service = stub;
    confirm = { open: vi.fn().mockResolvedValue(false) };
    await TestBed.configureTestingModule({
      imports: [DistributedEvents],
      providers: [
        provideRouter([{ path: 'platform/distributed-events', children: [] }]),
        { provide: PlatformLocation, useClass: MockPlatformLocation },
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en'], {
          getTranslation: () =>
            of({
              distributedEvents: {
                confirm: '{{scope}} | {{count}} | {{filter}} | {{before}}',
                confirmation: {
                  filterQuestion: {
                    redeliver: 'Redeliver {{count}} dead letters matching the current filter?',
                  },
                  result: {
                    redecode:
                      'Re-decoded {{count}} · Handed off {{deferred}} · Skipped {{skipped}}',
                  },
                },
              },
            }),
        }),
        //#endif
        { provide: DistributedEventService, useValue: service },
        { provide: DistributedEventRecoveryConfirmService, useValue: confirm },
        { provide: AuthService, useValue: { currentUser: signal({ tenantId }) } },
        {
          provide: AccountPreferencesService,
          useValue: { timeZone: signal('UTC'), displayLocale: signal('en') },
        },
      ],
    }).compileComponents();
    router = TestBed.inject(Router);
    await router.navigate(['/platform/distributed-events'], { queryParams: query });
    TestBed.inject(AuthorizationService).setPermissions({
      permissions: [
        PERMISSIONS.distributedEvents.default,
        ...(manage ? [PERMISSIONS.distributedEvents.manage] : []),
      ],
      isSuperAdmin: false,
      versionToken: 'r1',
    });
    fixture = TestBed.createComponent(DistributedEvents);
    component = fixture.componentInstance;
    fixture.detectChanges();
    await fixture.whenStable();
  }
  async function settle() {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }
  afterEach(() => fixture?.destroy());

  // 放不下的页签收进「更多」，页面不横向滚动（宿主四项、租户三项）
  it('collects the tabs that do not fit on narrow screens', async () => {
    await page.viewport(320, 800);
    onTestFinished(() => page.viewport(1280, 800));
    for (const tenantId of [null, 'tenant-1']) {
      TestBed.resetTestingModule();
      await setup(false, tenantId);
      await settle();
      const tabs = host().querySelector<HTMLElement>('app-page-tabs')!;
      const more = () => tabs.querySelector('[data-testid=page-tabs-more]');
      await expect.poll(more).not.toBeNull();
      expect(tabs.querySelectorAll('[data-overflow-item]')).toHaveLength(tenantId === null ? 4 : 3);
      expect(tabs.querySelector('[role=tab][aria-selected=true]')).not.toBeNull();
      expect(tabs.scrollWidth).toBeLessThanOrEqual(tabs.clientWidth);
      fixture.destroy();
    }
  });
  //#if (IncludeLocalization)

  it('updates the tab and status names when the texts change', async () => {
    await setup(true);
    TestBed.inject(TranslocoService).setTranslation(
      { distributedEvents: { view: { outbox: 'Sent messages' }, state: { sent: 'Delivered' } } },
      'en',
    );
    await settle();
    expect(host().querySelector('[data-page-tab=outbox]')!.textContent).toContain('Sent messages');
    expect(statusItem('sent').textContent).toContain('Delivered');
  });
  //#endif

  it('shows read-only metadata and hides every management and payload entry point', async () => {
    await setup(false, null, { record: OUTBOX.id });
    await settle();
    expect(fixture.nativeElement.querySelector('[data-testid="event-send-test"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('[data-testid="event-selection-bar"]')).toBeNull();
    expect(document.querySelector('[data-testid="event-payload"]')).toBeNull();
    const sheet = fixture.debugElement.query(By.directive(DistributedEventRecordSheet))
      .componentInstance as DistributedEventRecordSheet;
    sheet.loadPayload();
    expect(service.getOutboxPayload).not.toHaveBeenCalled();
    expect(service.getOutbox).toHaveBeenCalledWith(OUTBOX.id);
  });

  it('hides host-only views and never sends a database parameter from a tenant session', async () => {
    await setup(false, 'tenant-1', { view: 'rejections', database: 'host' });
    await settle();
    expect(component.view()).toBe('outbox');
    expect(service.getRejectionList).not.toHaveBeenCalled();
    expect(fixture.nativeElement.querySelector('[data-testid="event-database"]')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toMatch(/Current tenant|Physical database/);
    expect(fixture.nativeElement.querySelector('[data-page-tab="rejections"]')).toBeNull();
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]).not.toHaveProperty('database');
  });

  it('shows no tenant or database selector in host scope and sends no scope parameters', async () => {
    await setup(true);
    await settle();
    expect(fixture.nativeElement.querySelector('[data-testid="event-database"]')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toMatch(/Current tenant|Physical database/);
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]).not.toHaveProperty('database');
    expect(service.getStatus).toHaveBeenCalledWith();
  });

  it('restores URL filters, pagination and an exact long record ID', async () => {
    await setup(true, null, {
      status: 'deadLettered',
      keyword: 'event-1',
      page: '2',
      pageSize: '20',
      record: OUTBOX.id,
    });
    expect(component.recordId()).toBe(OUTBOX.id);
    expect(component.page()).toBe(2);
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]).toMatchObject({
      status: 'deadLettered',
      keyword: 'event-1',
      offset: 40,
      limit: 20,
    });
    component.jump('inbox', 'failed', 'order.paid');
    await settle();
    expect(router.url).toContain('view=inbox');
    expect(router.url).toContain('eventName=order.paid');
    expect(component.recordId()).toBeNull();
    expect(component.page()).toBe(0);
  });

  it('uses an unpaged filter and the original loading cutoff for batch recovery', async () => {
    await setup(true, null, { status: 'deadLettered', eventName: 'order.paid' });
    const before = component.cutoff();
    await component.recover('filter');
    const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
    //#if (IncludeLocalization)
    expect(options.criteria).toContain('distributedEvents.state.deadLettered');
    //#else
    expect(options.criteria).toContain('Dead letter');
    //#endif
    options.action!().subscribe();
    expect(service.redeliver).toHaveBeenCalledWith({
      filter: {
        before,
        eventName: 'order.paid',
        keyword: undefined,
        errorCode: undefined,
        consumer: undefined,
        reason: undefined,
      },
    });
    expect(service.redeliver.mock.calls[0][0].filter).not.toHaveProperty('offset');
    expect(service.redeliver.mock.calls[0][0].filter).not.toHaveProperty('limit');
  });

  it('requires explicit confirmation before re-executing an already processed handler', async () => {
    await setup(true, null, { view: 'inbox', status: 'processed' });
    await component.recover('filter');
    const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
    //#if (IncludeLocalization)
    expect(options.message).toContain('distributedEvents.replayWarning');
    //#else
    expect(options.message).toContain('execute the handler again');
    //#endif
    expect(service.replay).not.toHaveBeenCalled();
  });

  it('reports handoff separately from completed re-decodes', async () => {
    await setup(true, null, { view: 'rejections', status: 'pending' });
    const notice = vi.spyOn(toast, 'success').mockReturnValue('handoff');
    try {
      const row: Dto.DistributedEventRejectionOutputDto = {
        id: '7',
        transport: 'RabbitMQ',
        coordinates: {},
        reason: 'invalid-envelope',
        error: 'Safe reason.',
        status: 'pending',
        redecodeCount: 0,
        receivedAt: '2026-11-09T00:00:00Z',
        lastModificationTime: '2026-11-09T00:00:00Z',
      };
      service.redecode.mockReturnValue(of({ affectedCount: 3, deferredCount: 2, skipped: [] }));
      await component.recover('single', row);
      const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
      options.action!().subscribe();
      expect(notice).toHaveBeenCalledWith('Re-decoded 1 · Handed off 2 · Skipped 0');
    } finally {
      notice.mockRestore();
    }
  });

  it('can discard queued re-decodes by the exact current status without allowing re-decode again', async () => {
    await setup(true, null, { view: 'rejections', status: 'redecodePending' });
    expect(component.bulkAllowed()).toBe(false);
    expect(component.bulkDiscardAllowed()).toBe(true);
    service.discard.mockReturnValue(of({ affectedCount: 1, deferredCount: 0, skipped: [] }));
    await component.recover('filter', undefined, true);
    const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
    options.action!().subscribe();
    expect(service.discard).toHaveBeenCalledWith({
      filter: expect.objectContaining({ status: 'redecodePending' }),
    });
    expect(service.redecode).not.toHaveBeenCalled();
  });

  it('cancels a previous payload request when the opened record changes', async () => {
    await setup(true, null, { record: OUTBOX.id });
    const delayed = new Subject<Dto.DistributedEventPayloadOutputDto>();
    service.getOutboxPayload.mockReturnValueOnce(delayed);
    const sheet = fixture.debugElement.query(By.directive(DistributedEventRecordSheet))
      .componentInstance as DistributedEventRecordSheet;
    sheet.loadPayload();
    component.openRecord('2');
    await settle();
    delayed.next({ payload: 'stale secret' });
    delayed.complete();
    expect(sheet.payload()).toBeNull();
    expect(sheet.payloadLoading()).toBe(false);
  });

  it('keeps the list and selection when only the opened record changes, and refetches on refresh', async () => {
    await setup(true);
    component.selected.set([OUTBOX.id]);
    const calls = service.getOutboxList.mock.calls.length;
    component.openRecord(OUTBOX.id);
    await settle();
    expect(component.recordId()).toBe(OUTBOX.id);
    component.closeDetail();
    await settle();
    expect(component.recordId()).toBeNull();
    expect(service.getOutboxList).toHaveBeenCalledTimes(calls);
    expect(component.selected()).toEqual([OUTBOX.id]);
    component.reload();
    await settle();
    expect(service.getOutboxList).toHaveBeenCalledTimes(calls + 1);
  });

  it('does not refetch when closing a record opened from a filtered link', async () => {
    await setup(true, null, { record: OUTBOX.id, status: 'deadLettered' });
    const calls = service.getOutboxList.mock.calls.length;
    const catalogCalls = service.getCatalog.mock.calls.length;
    component.closeDetail();
    await settle();
    expect(component.recordId()).toBeNull();
    expect(component.query()['status']).toBe('deadLettered');
    expect(service.getOutboxList).toHaveBeenCalledTimes(calls);
    expect(service.getCatalog).toHaveBeenCalledTimes(catalogCalls);
  });

  it('hides test publication in tenant scope', async () => {
    await setup(true, 'tenant-1');
    expect(component.canTest()).toBe(false);
    component.sendTest();
    expect(service.sendTestEvent).not.toHaveBeenCalled();
  });

  const START = '2026-01-01T00:00:00.000Z';
  const END = '2026-01-08T00:00:00.000Z';
  const host = () => fixture.nativeElement as HTMLElement;

  it('sends a valid URL time range to the list and the recovery filter and lists it in the confirmation', async () => {
    await setup(true, null, { status: 'deadLettered', startTime: START, endTime: END });
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]).toMatchObject({
      startTime: START,
      endTime: END,
      before: component.cutoff(),
    });
    expect(component.selectedRange()).toBeDefined();
    await component.recover('filter');
    const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
    //#if (IncludeLocalization)
    expect(options.criteria).toContain('distributedEvents.field.timeRange');
    //#else
    expect(options.criteria).toContain('Time range');
    //#endif
    expect(options.criteria).toContain(
      `[${formatAppDate(START, 'full', 'UTC', 'en')}, ${formatAppDate(END, 'full', 'UTC', 'en')})`,
    );
    expect(options.cutoff).not.toBe('');
    options.action!().subscribe();
    expect(service.redeliver.mock.calls[0][0].filter).toMatchObject({
      before: component.cutoff(),
      startTime: START,
      endTime: END,
    });
  });

  it.each([
    { startTime: START },
    { startTime: 'yesterday', endTime: END },
    { startTime: END, endTime: START },
    // 浏览器能解析、接口会拒绝的日期写法（缺时区）
    { startTime: '2026-11-01', endTime: '2026-11-07' },
    { startTime: '2026-11-01T00:00:00', endTime: '2026-11-07T23:59:59' },
  ])(
    'treats an incomplete, malformed, zoneless or reversed URL range as unfiltered (%o)',
    async (range) => {
      await setup(true, null, { status: 'deadLettered', ...(range as Record<string, string>) });
      const input = service.getOutboxList.mock.calls.at(-1)?.[0];
      expect(input).not.toHaveProperty('startTime');
      expect(input).not.toHaveProperty('endTime');
      expect(component.selectedRange()).toBeUndefined();
      await component.recover('filter');
      const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
      options.action!().subscribe();
      expect(service.redeliver.mock.calls[0][0].filter).not.toHaveProperty('startTime');
      expect(service.redeliver.mock.calls[0][0].filter).not.toHaveProperty('endTime');
    },
  );

  it('writes the selected days in the display time zone as UTC bounds and returns to the first page', async () => {
    await setup(true, null, { page: '3' });
    component.onRangeChange([new Date(2026, 0, 1), new Date(2026, 0, 7)]);
    await settle();
    expect(component.query()['startTime']).toBe(START);
    expect(component.query()['endTime']).toBe(END);
    expect(component.page()).toBe(0);
    component.onRangeChange(null);
    await settle();
    expect(component.query()['startTime']).toBeUndefined();
  });

  it('clears the time range when switching tabs or jumping to another view', async () => {
    await setup(true, null, { startTime: START, endTime: END });
    component.setView('inbox');
    await settle();
    expect(component.timeRange()).toBeNull();
    await router.navigate(['/platform/distributed-events'], {
      queryParams: { view: 'inbox', startTime: START, endTime: END },
    });
    await settle();
    component.jump('outbox', 'deadLettered');
    await settle();
    expect(router.url).not.toContain('startTime');
    expect(router.url).not.toContain('endTime');
  });

  it('sends an explicit-offset URL range to the list and the recovery filter as UTC', async () => {
    await setup(true, null, {
      status: 'deadLettered',
      startTime: '2026-01-01T08:00:00+08:00',
      endTime: '2026-01-08T08:00:00.000+08:00',
    });
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]).toMatchObject({
      startTime: START,
      endTime: END,
    });
    expect(component.selectedRange()).toBeDefined();
    await component.recover('filter');
    (confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions).action!().subscribe();
    expect(service.redeliver.mock.calls[0][0].filter).toMatchObject({
      startTime: START,
      endTime: END,
    });
  });

  it('shows a test event sent while the outbox is filtered to historical dates', async () => {
    await setup(true, null, { view: 'outbox', startTime: START, endTime: END });
    const sent: Dto.DistributedEventOutboxOutputDto = {
      ...OUTBOX,
      id: '42',
      eventId: 'test-event',
      eventName: 'event-bus.test',
      status: 'sent',
    };
    // 只有不带时间范围、按新事件 ID 查询时才返回新事件；还带着历史日期时照旧只有旧记录
    service.getOutboxList.mockImplementation((input: Dto.GetDistributedEventOutboxInputDto) =>
      of(
        !input.startTime && !input.endTime && input.keyword === 'test-event'
          ? { items: [sent], totalCount: 1 }
          : { items: [OUTBOX], totalCount: 1 },
      ),
    );
    component.sendTest();
    await settle();
    expect(component.query()['startTime']).toBeUndefined();
    expect(component.query()['endTime']).toBeUndefined();
    expect(host().querySelector('[data-record-id="42"]')).not.toBeNull();
    expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).toBeNull();
  });

  it('blocks recovery by filter while the list request is pending and then uses that load', async () => {
    await setup(true, null, { status: 'deadLettered' });
    const pending = new Subject<{
      items: Dto.DistributedEventOutboxOutputDto[];
      totalCount: number;
    }>();
    service.getOutboxList.mockReturnValueOnce(pending);
    component.onRangeChange([new Date(2026, 0, 1), new Date(2026, 0, 7)]);
    await settle();
    const filterButton = () =>
      Array.from(host().querySelectorAll('[data-testid=event-selection-bar] button')).at(
        -1,
      ) as HTMLButtonElement;
    // 旧行与旧总数还在，但新条件的结果未到，按条件恢复不可用
    expect(component.loading()).toBe(true);
    expect(component.totalCount()).toBe(1200);
    expect(filterButton().disabled).toBe(true);
    await component.recover('filter');
    expect(confirm.open).not.toHaveBeenCalled();

    const loadedBefore = service.getOutboxList.mock.calls.at(-1)?.[0].before;
    pending.next({ items: [OUTBOX], totalCount: 7 });
    pending.complete();
    await settle();
    expect(filterButton().disabled).toBe(false);
    await component.recover('filter');
    const options = confirm.open.mock.calls[0][0] as DistributedEventRecoveryOptions;
    expect(options.header).toContain('Redeliver 7 dead letters');
    expect(options.cutoff).toBe(formatAppDate(loadedBefore, 'full', 'UTC', 'en'));
    options.action!().subscribe();
    expect(service.redeliver.mock.calls[0][0].filter).toMatchObject({
      before: loadedBefore,
      startTime: START,
      endTime: END,
    });
  });

  it('drops rows from the previous filter when loading a changed filter fails', async () => {
    await setup(true, null, { status: 'deadLettered' });
    expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).not.toBeNull();
    expect(component.totalCount()).toBe(1200);
    const notice = vi.spyOn(toast, 'error').mockReturnValue('load-failed');
    try {
      service.getOutboxList.mockReturnValueOnce(throwError(() => new Error('offline')));
      component.onRangeChange([new Date(2026, 0, 1), new Date(2026, 0, 7)]);
      await settle();
      expect(component.timeRange()).toEqual({ startTime: START, endTime: END });
      // 旧条件下的行与总数不留下，进入可重试的空态
      expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).toBeNull();
      expect(component.totalCount()).toBe(0);
      expect(host().querySelector('[data-testid=event-load-error]')).not.toBeNull();
      expect(notice).not.toHaveBeenCalled();
      // 选择条里"按当前筛选重投"不可用，直接调用也不会拿旧总数开确认框
      const filterButton = Array.from(
        host().querySelectorAll('[data-testid=event-selection-bar] button'),
      ).at(-1) as HTMLButtonElement;
      expect(filterButton.disabled).toBe(true);
      await component.recover('filter');
      expect(confirm.open).not.toHaveBeenCalled();
    } finally {
      notice.mockRestore();
    }
  });

  it('clears the rows and offers a retry when a refresh fails, then recovers on retry', async () => {
    await setup(true);
    expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).not.toBeNull();
    const notice = vi.spyOn(toast, 'error').mockReturnValue('refresh-failed');
    try {
      service.getOutboxList.mockReturnValueOnce(throwError(() => new Error('offline')));
      component.reload();
      await settle();
      expect(notice).not.toHaveBeenCalled();
      expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).toBeNull();
      expect(component.totalCount()).toBe(0);
      expect(host().querySelector('[data-testid=event-load-error]')).not.toBeNull();
      component.reload();
      await settle();
      expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).not.toBeNull();
      expect(notice).not.toHaveBeenCalled();
    } finally {
      notice.mockRestore();
    }
  });

  it('shows a retryable failure inside the mounted table body only when the first load fails', async () => {
    const failing = mockService();
    failing.getOutboxList.mockReturnValueOnce(throwError(() => new Error('offline')));
    await setup(true, null, {}, failing);
    const error = host().querySelector('[data-testid=event-load-error]')!;
    expect(error.getAttribute('data-slot')).toBe('empty');
    // 表头保持挂载，失败占位在表体的跨列单元格里，与骨架同处一个表体
    const table = host().querySelector('[data-testid=event-table]')!;
    expect(table.querySelector('thead th')).not.toBeNull();
    expect(error.closest('tbody td[colspan]')?.closest('[data-testid=event-table]')).toBe(table);
    expect(error.querySelector('[role=alert]')).not.toBeNull();
    (error.querySelector('button') as HTMLButtonElement).click();
    await settle();
    expect(host().querySelector('[data-testid=event-load-error]')).toBeNull();
    expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).not.toBeNull();
  });

  it('shows no results inside the mounted table body', async () => {
    await setup(true, null, { view: 'inbox' });
    const table = host().querySelector('[data-testid=event-table]')!;
    const empty = host().querySelector('[data-testid=event-empty]')!;
    expect(empty.getAttribute('data-slot')).toBe('empty');
    expect(table.querySelector('thead th')).not.toBeNull();
    expect(empty.closest('tbody td[colspan]')?.closest('[data-testid=event-table]')).toBe(table);
    expect(host().querySelector('[data-testid=event-load-error]')).toBeNull();
  });

  // 目录详情取自目录请求：失败时不展示旧目录，在抽屉里原位重试；等待时用骨架
  it('retries a failed catalog in the detail sheet and shows its skeleton while waiting', async () => {
    const item: Dto.DistributedEventCatalogOutputDto = {
      eventName: 'order.paid',
      outgoing: true,
      incoming: false,
      consumers: [],
      pendingOutbox: 0,
      pendingInbox: 0,
      deadLettered: 0,
      failedInbox: 0,
    };
    const stub = mockService();
    stub.getCatalog.mockReturnValueOnce(throwError(() => new Error('Catalog unavailable')));
    await setup(true, null, { view: 'catalog', record: 'order.paid' }, stub);
    await settle();
    expect(component.catalogDetail()).toBeNull();
    expect(document.body.textContent).toContain('Catalog unavailable');

    const pending = new Subject<Dto.DistributedEventCatalogOutputDto[]>();
    service.getCatalog.mockReturnValueOnce(pending);
    document.querySelector<HTMLButtonElement>('[data-testid=event-detail-retry]')!.click();
    await settle();
    expect(document.querySelector('app-dialog-loading')).not.toBeNull();

    pending.next([item]);
    pending.complete();
    await settle();
    expect(document.querySelector('app-dialog-loading')).toBeNull();
    expect(document.querySelector('[data-testid=event-detail-summary]')).not.toBeNull();
  });

  it('hides the time range on the event catalog', async () => {
    await setup(true, null, { view: 'catalog' });
    expect(host().querySelector('[data-testid=event-time-range]')).toBeNull();
    expect(host().querySelector('[data-testid=event-status-filter]')).toBeNull();
  });

  it('orders time range, reset and secondary refresh and keeps focus while loading', async () => {
    const width = document.body.style.width;
    document.body.style.width = '3200px';
    onTestFinished(() => {
      document.body.style.width = width;
    });
    await setup(true);
    const refresh = host().querySelector('[data-testid=event-refresh]') as HTMLButtonElement;
    const range = host().querySelector('[data-testid=event-time-range]')!;
    const reset = host().querySelector<HTMLButtonElement>('[data-testid="reset-filters"]')!;
    expect(range.parentElement).toBe(reset.parentElement);
    expect(range.parentElement!.parentElement).toBe(refresh.parentElement);
    expect(range.compareDocumentPosition(reset)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    expect(reset.compareDocumentPosition(refresh)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    expect(reset.disabled).toBe(true);
    expect(range.compareDocumentPosition(refresh)).toBe(Node.DOCUMENT_POSITION_FOLLOWING);
    expect(refresh.classList).toContain('bg-secondary');
    const pending = new Subject<{
      items: Dto.DistributedEventOutboxOutputDto[];
      totalCount: number;
    }>();
    service.getOutboxList.mockReturnValueOnce(pending);
    refresh.focus();
    refresh.click();
    fixture.detectChanges();
    expect(document.activeElement).toBe(refresh);
    expect(refresh.disabled).toBe(false);
    expect(refresh.querySelector('hlm-spinner')).not.toBeNull();
    pending.next({ items: [OUTBOX], totalCount: 1 });
    pending.complete();
    await settle();
    expect(refresh.querySelector('hlm-spinner')).toBeNull();
  });

  it('requests the status snapshot apart from the list and only on first load, tab switch, refresh and writes', async () => {
    await setup(true, null, { status: 'deadLettered' });
    expect(service.getStatus).toHaveBeenCalledTimes(1);
    component.update({ keyword: 'order' });
    await settle();
    component.changePage(1);
    await settle();
    expect(service.getOutboxList).toHaveBeenCalledTimes(3);
    expect(service.getStatus).toHaveBeenCalledTimes(1);
    component.setView('inbox');
    await settle();
    expect(service.getStatus).toHaveBeenCalledTimes(2);
    component.reload();
    await settle();
    expect(service.getStatus).toHaveBeenCalledTimes(3);
    component.setView('outbox');
    await settle();
    component.update({ status: 'deadLettered' });
    await settle();
    confirm.open.mockImplementationOnce(async (options: DistributedEventRecoveryOptions) => {
      options.action!().subscribe();
      return true;
    });
    await component.recover('filter');
    await settle();
    expect(service.getStatus).toHaveBeenCalledTimes(5);
  });

  it('shows a one-digit spinner in every tab count until the first snapshot and keeps old counts on refresh', async () => {
    const pending = new Subject<Dto.DistributedEventStatusOutputDto>();
    const stub = mockService();
    stub.getStatus.mockReturnValueOnce(pending);
    await setup(true, null, {}, stub);
    const counts = () =>
      Array.from(host().querySelectorAll('[role=tab] [data-testid=page-tab-count]'));
    // 三个记录页签都放转圈，列表照常先到
    expect(counts()).toHaveLength(3);
    expect(counts().every((count) => count.querySelector('hlm-spinner'))).toBe(true);
    expect(host().querySelector(`[data-record-id="${OUTBOX.id}"]`)).not.toBeNull();
    pending.next(STATUS);
    pending.complete();
    await settle();
    expect(counts().map((count) => count.textContent?.trim())).toEqual(['1', '0', '0']);
    const refreshing = new Subject<Dto.DistributedEventStatusOutputDto>();
    service.getStatus.mockReturnValueOnce(refreshing);
    component.reload();
    await settle();
    expect(component.statusLoading()).toBe(true);
    expect(counts().map((count) => count.textContent?.trim())).toEqual(['1', '0', '0']);
    // 有快照时重载：传输行与指标卡保留并淡化
    expect(host().querySelector('[data-testid=event-transport-row]')!.classList).toContain(
      'opacity-50',
    );
    expect(host().querySelector('[data-testid=event-statistics-grid]')!.classList).toContain(
      'opacity-50',
    );
    refreshing.next({ ...STATUS, deadLettered: 3 });
    refreshing.complete();
    await settle();
    expect(counts()[0].textContent?.trim()).toBe('3');
  });

  // 计数晚到会把页签撑宽，直达的末项仍要留在行内，收起部分的件数合计标在「更多」上
  it('keeps a deep-linked last tab in the row when the counts arrive later', async () => {
    await page.viewport(320, 800);
    onTestFinished(() => page.viewport(1280, 800));
    const pending = new Subject<Dto.DistributedEventStatusOutputDto>();
    const stub = mockService();
    stub.getStatus.mockReturnValueOnce(pending);
    await setup(true, null, { view: 'catalog' }, stub);
    const tabs = host().querySelector<HTMLElement>('app-page-tabs')!;
    const more = () => tabs.querySelector('[data-testid=page-tabs-more]');
    await expect.poll(more).not.toBeNull();
    pending.next({ ...STATUS, deadLettered: 123, failedInbox: 456 });
    pending.complete();
    await settle();
    await expect
      .poll(() => more()!.querySelector('[data-testid=page-tab-count]')?.textContent?.trim())
      .toBe('579');
    expect(tabs.querySelector('[role=tab][data-page-tab=catalog]')).not.toBeNull();
    expect(tabs.scrollWidth).toBeLessThanOrEqual(tabs.clientWidth);
  });

  it('clears the status snapshot when it fails, shows a dash in every tab count and retries in place', async () => {
    await setup(true);
    const counts = () =>
      Array.from(host().querySelectorAll('[role=tab] [data-testid=page-tab-count]'));
    expect(counts().map((count) => count.textContent?.trim())).toEqual(['1', '0', '0']);
    service.getStatus.mockReturnValueOnce(throwError(() => new Error('offline')));
    component.reload();
    await settle();
    expect(component.status()).toBeNull();
    expect(counts().map((count) => count.textContent?.trim())).toEqual(['—', '—', '—']);
    expect(host().querySelector('[data-testid=event-transport-row]')).toBeNull();
    const failed = host().querySelector<HTMLElement>('[data-testid=event-status-failed]')!;
    expect(failed).not.toBeNull();
    // 失败后重试：传输行与指标卡用骨架占位，不整块收起
    const retrying = new Subject<Dto.DistributedEventStatusOutputDto>();
    service.getStatus.mockReturnValueOnce(retrying);
    failed.querySelector<HTMLButtonElement>('button')!.click();
    await settle();
    expect(host().querySelector('[data-testid=event-status-failed]')).toBeNull();
    expect(host().querySelector('[data-testid=event-transport-loading]')).not.toBeNull();
    expect(host().querySelector('[data-testid=event-statistics-loading]')).not.toBeNull();
    retrying.next(STATUS);
    retrying.complete();
    await settle();
    expect(host().querySelector('[data-testid=event-statistics-loading]')).toBeNull();
    expect(counts().map((count) => count.textContent?.trim())).toEqual(['1', '0', '0']);
  });

  // 分段项的值是绑定的输入，不反映到 DOM 属性上，从指令实例读
  const statusItems = () =>
    fixture.debugElement
      .queryAll(By.css('[data-testid=event-status-filter] [data-value]'))
      .map((node) => ({
        value: node.injector.get(BrnToggleGroupItem).value(),
        button: node.nativeElement as HTMLButtonElement,
      }));
  const statusItem = (value: string) => statusItems().find((item) => item.value === value)!.button;
  const selectedStatus = () =>
    statusItems()
      .filter((item) => item.button.getAttribute('data-state') === 'on')
      .map((item) => item.value);

  it('keeps handled rejections in the last cell and shows the selected one there', async () => {
    await setup(true, null, { view: 'rejections' });
    expect(statusItems().map((item) => item.value)).toEqual(['all', 'pending', 'redecodePending']);
    const more = () => host().querySelector('[data-testid=segments-more]')!;
    expect(more().getAttribute('data-state')).toBe('off');

    await router.navigate(['/platform/distributed-events'], {
      queryParams: { view: 'rejections', status: 'discarded' },
    });
    await settle();
    expect(service.getRejectionList.mock.calls.at(-1)?.[0]?.status).toBe('discarded');
    expect(more().getAttribute('data-state')).toBe('on');
    expect(more().textContent).toMatch(/discarded/i);
    expect(selectedStatus()).toEqual([]);
  });

  // 首项「全部」；已选项再点不取消、不重复请求；点「全部」只清状态，保留其他筛选
  it('filters status with a segment whose All clears only the status', async () => {
    await setup(true, null, { eventName: 'order.paid' });
    expect(statusItems().map((item) => item.value)).toEqual([
      'all',
      'pending',
      'sent',
      'deadLettered',
    ]);
    expect(selectedStatus()).toEqual(['all']);
    expect(host().querySelector('app-faceted-filter')?.textContent).not.toMatch(/status/i);

    statusItem('deadLettered').click();
    await settle();
    expect(component.query()['status']).toBe('deadLettered');
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]?.status).toBe('deadLettered');
    expect(selectedStatus()).toEqual(['deadLettered']);

    const calls = service.getOutboxList.mock.calls.length;
    statusItem('deadLettered').click();
    await settle();
    expect(component.query()['status']).toBe('deadLettered');
    expect(selectedStatus()).toEqual(['deadLettered']);
    expect(service.getOutboxList).toHaveBeenCalledTimes(calls);

    statusItem('all').click();
    await settle();
    expect(component.query()['status']).toBeUndefined();
    expect(component.query()['eventName']).toBe('order.paid');
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]).toMatchObject({
      status: undefined,
      eventName: 'order.paid',
    });
    expect(selectedStatus()).toEqual(['all']);
  });

  // 无效值（含别的页签的状态）按「全部」处理：分段、请求与筛选激活判断一致；合法深链选中对应项
  it('treats a status outside the current tab as All and selects a valid deep link', async () => {
    await setup(true, null, { status: 'processed' });
    expect(selectedStatus()).toEqual(['all']);
    expect(service.getOutboxList.mock.calls.at(-1)?.[0]?.status).toBeUndefined();
    expect(component.hasActiveFilters()).toBe(false);

    await router.navigate(['/platform/distributed-events'], {
      queryParams: { view: 'inbox', status: 'processed' },
    });
    await settle();
    expect(selectedStatus()).toEqual(['processed']);
    expect(service.getInboxList.mock.calls.at(-1)?.[0]?.status).toBe('processed');
    expect(component.hasActiveFilters()).toBe(true);

    // 目录页没有状态分段：带状态参数也不算生效的筛选
    await router.navigate(['/platform/distributed-events'], {
      queryParams: { view: 'catalog', status: 'pending' },
    });
    await settle();
    expect(component.hasActiveFilters()).toBe(false);
  });

  it('shows the transport name with one health badge and relative report times', async () => {
    await setup(true);
    component.status.set({
      ...STATUS,
      transportStatusChangedAt: '2026-01-01T10:20:30Z',
      transportReportedAt: '2026-01-01T11:22:33Z',
    });
    await settle();
    const row = host().querySelector('[data-testid=event-transport-row]')!;
    expect(row.querySelector('[data-testid=event-transport-name]')?.textContent).toContain(
      'RabbitMQ',
    );
    expect(row.querySelectorAll('[hlmBadge]')).toHaveLength(1);
    expect(row.querySelector('[hlmBadge]')?.className).toContain("before:content-['']");
    expect(
      row.querySelector('[data-testid=event-transport-reported] time')?.getAttribute('datetime'),
    ).toBe('2026-01-01T11:22:33Z');
    expect(row.querySelector('p')?.classList).toContain('text-xs');
    const send = host().querySelector('app-page-header [data-testid=event-send-test]')!;
    expect(send.classList).toContain('bg-background');
  });

  describe('selection bar', () => {
    const rejection = (
      id: string,
      status: Dto.DistributedEventRejectionStatus,
    ): Dto.DistributedEventRejectionOutputDto => ({
      id,
      transport: 'RabbitMQ',
      coordinates: {},
      reason: 'invalid-payload',
      error: 'Invalid payload.',
      status,
      redecodeCount: 0,
      receivedAt: '2026-11-09T00:00:00Z',
      lastModificationTime: '2026-11-09T00:00:00Z',
    });
    const bar = () => host().querySelector('[data-testid=event-selection-bar]');
    const buttons = () =>
      Array.from(bar()?.querySelectorAll('button') ?? []) as HTMLButtonElement[];

    it('stays hidden until records are selected or the status allows recovery by condition', async () => {
      await setup(true);
      expect(bar()).toBeNull();
      component.selected.set([OUTBOX.id]);
      await settle();
      expect(bar()).not.toBeNull();
      expect(buttons().find((b) => /redeliver/i.test(b.textContent!))?.disabled).toBe(false);
      buttons()[0].click();
      await settle();
      expect(component.selected()).toEqual([]);
      expect(bar()).toBeNull();
    });

    it('offers recovery by the current filter for dead letters with the selected action disabled at zero', async () => {
      await setup(true, null, { status: 'deadLettered' });
      expect(bar()).not.toBeNull();
      // 取消选择、重投已选（0）、按当前筛选重投
      expect(buttons()).toHaveLength(3);
      expect(buttons().map((button) => button.disabled)).toEqual([true, true, false]);
    });

    it('counts and submits only the rejections each action applies to', async () => {
      await setup(true, null, { view: 'rejections' });
      service.getRejectionList.mockReturnValue(
        of({
          items: [rejection('1', 'pending'), rejection('2', 'redecodePending')],
          totalCount: 2,
        }),
      );
      component.reload();
      await settle();
      component.selected.set(['1', '2']);
      await settle();
      expect(component.selectedForRecovery()).toEqual(['1']);
      expect(component.selectedForDiscard()).toEqual(['1', '2']);
      // 取消选择、重新解码已选、丢弃已选；状态未筛选时没有按条件的入口
      expect(buttons().map((button) => button.disabled)).toEqual([false, false, false]);
      service.redecode.mockReturnValue(of({ affectedCount: 1, deferredCount: 0, skipped: [] }));
      await component.recover('selected');
      (confirm.open.mock.calls.at(-1)![0] as DistributedEventRecoveryOptions).action!().subscribe();
      expect(service.redecode).toHaveBeenCalledWith({ ids: ['1'] });
      // 恢复成功后列表重新加载并清空勾选，重新勾选后再丢弃
      await settle();
      component.selected.set(['1', '2']);
      service.discard.mockReturnValue(of({ affectedCount: 2, deferredCount: 0, skipped: [] }));
      await component.recover('selected', undefined, true);
      (confirm.open.mock.calls.at(-1)![0] as DistributedEventRecoveryOptions).action!().subscribe();
      expect(service.discard).toHaveBeenCalledWith({ ids: ['1', '2'] });
    });

    it('offers discard by the current filter for pending and queued rejections', async () => {
      await setup(true, null, { view: 'rejections', status: 'redecodePending' });
      expect(component.bulkDiscardAllowed()).toBe(true);
      expect(buttons().some((button) => /filter/i.test(button.textContent!))).toBe(true);
    });
  });
});
