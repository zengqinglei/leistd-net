import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { NotificationOutputDto } from '../../shared/dtos/notification.dto';
import { PagedResultDto } from '../../shared/dtos/paged-result.dto';
import { NOTIFICATION_ICONS, NotificationService } from './notification-service';
import { SignalRService } from './signalr-service';

import type { Mock } from 'vitest';

/** 通知的连接闭环：init() 是 SignalR 连接的实际调用方，铃铛组件每次初始化都会走到这里。 */
describe('NotificationService', () => {
  let service: NotificationService;
  let signalR: SignalRService;
  let httpMock: HttpTestingController;

  function notification(id: string, creationTime: string): NotificationOutputDto {
    return { id, title: id, type: 'info', urgency: 'normal', isRead: false, creationTime };
  }

  function page(...items: NotificationOutputDto[]): PagedResultDto<NotificationOutputDto> {
    return { totalCount: items.length, items };
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
                provideHttpClient(),
                provideHttpClientTesting(),
            ],
    });

    service = TestBed.inject(NotificationService);
    signalR = TestBed.inject(SignalRService);
    httpMock = TestBed.inject(HttpTestingController);

    vi.spyOn(console, 'error').mockReturnValue(undefined);
    vi.spyOn(signalR, 'connect').mockResolvedValue();
  });

  afterEach(() => httpMock.verify());

  it('announces live pushes only, not what a history read brings in', async () => {
    const announced: string[] = [];
    service.pushed$.subscribe((item) => announced.push(item.id));
    const urgent = (id: string): NotificationOutputDto => ({
      ...notification(id, '2026-01-01T00:00:00Z'),
      urgency: 'urgent',
    });

    const init = service.init();
    httpMock.expectOne('/api/v1/notifications?limit=50').flush(page(urgent('first')));
    await init;
    const reread = service.loadNotifications();
    httpMock
      .expectOne('/api/v1/notifications?limit=50')
      .flush(page(urgent('missed'), urgent('first')));
    await reread;

    expect(service.notifications()).toHaveLength(2);
    expect(announced).toEqual([]);

    signalR.receiveNotification(urgent('live'));
    expect(announced).toEqual(['live']);
  });

  it('rereads the history once the connection comes back, without announcing it', async () => {
    const announced: string[] = [];
    service.pushed$.subscribe((item) => announced.push(item.id));
    const init = service.init();
    httpMock.expectOne('/api/v1/notifications?limit=50').flush(page());
    await init;

    signalR['status'].set('connected');
    TestBed.tick();
    httpMock.expectNone('/api/v1/notifications?limit=50');

    signalR['status'].set('reconnecting');
    TestBed.tick();
    signalR['status'].set('connected');
    TestBed.tick();
    httpMock
      .expectOne('/api/v1/notifications?limit=50')
      .flush(page(notification('missed', '2026-01-01T00:00:00Z')));

    await vi.waitFor(() => expect(service.unreadCount()).toBe(1));
    expect(announced).toEqual([]);
  });

  it('shares the history request in flight and across shell remounts', async () => {
    const first = service.init();
    const second = service.init();
    httpMock.expectOne((req) => req.url === '/api/v1/notifications').flush(page());
    await Promise.all([first, second]);

    const remount = service.init();
    httpMock.expectNone((req) => req.url === '/api/v1/notifications');
    await remount;
    expect(signalR.connect).toHaveBeenCalledWith();
  });

  it('reads the history for a new subject after a successful initialization', async () => {
    const first = service.init();
    httpMock.expectOne('/api/v1/notifications?limit=50').flush(page());
    await first;

    await signalR.reset();
    const next = service.init();
    httpMock
      .expectOne('/api/v1/notifications?limit=50')
      .flush(page(notification('new-subject', '2026-01-01T00:00:00Z')));
    await next;
    expect(service.notifications().map((item) => item.id)).toEqual(['new-subject']);
  });
  //#if (TenantWorkspace)

  it('reads the history again when a workspace switch resets the active list', async () => {
    const first = service.init();
    httpMock.expectOne('/api/v1/notifications?limit=50').flush(page());
    await first;

    await signalR.setWorkspace('acme', true);
    const next = service.init();
    httpMock.expectOne('/api/v1/notifications?limit=50').flush(page());
    await next;
  });
  //#endif

  // 后端按 offset/limit 分页、越界返回 400：只传 limit，拿到的是分页结果而不是数组
  it('requests the newest page by limit and reads its items', async () => {
    const load = service.loadNotifications();
    const request = httpMock.expectOne((req) => req.url === '/api/v1/notifications');
    expect(request.request.params.get('limit')).toBe('50');
    expect(request.request.params.has('maxCount')).toBe(false);

    request.flush({ totalCount: 3, items: [notification('n-1', '2026-01-01T00:00:00Z')] });
    await load;

    expect(service.notifications().map((item) => item.id)).toEqual(['n-1']);
  });

  it('merges history with pushed notifications, newest first and without duplicates', async () => {
    // 先有一条实时推送进来，随后才拉到历史列表。
    signalR.notifications.set([notification('pushed', '2026-01-02T00:00:00Z')]);

    const init = service.init();
    httpMock
      .expectOne((req) => req.url === '/api/v1/notifications')
      .flush(
        page(
          notification('old', '2026-01-01T00:00:00Z'),
          notification('pushed', '2026-01-02T00:00:00Z'),
        ),
      );
    await init;

    // 推送那条已经在历史里，不能再插一遍——否则铃铛会显示两条一模一样的。
    expect(service.notifications().map((item) => item.id)).toEqual(['pushed', 'old']);
  });

  it('keeps a stale response out of the new auth subject list on mid-request switch', async () => {
    const init = service.init();
    const request = httpMock.expectOne((req) => req.url === '/api/v1/notifications');

    // 响应还没回来就登出/换人登录：reset 递增认证代际并清空列表。
    await signalR.reset();

    request.flush(page(notification('a-1', '2026-01-01T00:00:00Z')));
    await init;

    // 旧响应无条件写回共享 signal，就是把上一个用户的历史通知落到下一个人界面上。
    expect(service.notifications()).toEqual([]);
  });

  it('skips the connection from a stale init after a mid-request subject switch', async () => {
    (signalR.connect as Mock).mockClear();

    const init = service.init();
    const request = httpMock.expectOne((req) => req.url === '/api/v1/notifications');

    await signalR.reset();
    request.flush(page());
    await init;

    // 服务端 Cookie 此刻可能仍有效：这一轮 init 建成的连接会把 principal 定在
    // 上一个人身上，下一个用户的 connect() 见到活连接就直接复用了它。
    expect(signalR.connect).not.toHaveBeenCalled();
  });

  it('keeps a stale write response off the new subject list on a mid-request switch', async () => {
    signalR.notifications.set([notification('b-1', '2026-02-01T00:00:00Z')]);

    const cleared = service.clearAll();
    const request = httpMock.expectOne((req) => req.url === '/api/v1/notifications');

    await signalR.reset();
    signalR.notifications.set([notification('b-1', '2026-02-01T00:00:00Z')]);

    request.flush(null);
    await cleared;

    // A 的 clearAll 在途、B 登录并加载完自己的列表，这一句会把 B 的列表清空。
    expect(service.notifications().map((item) => item.id)).toEqual(['b-1']);
  });

  it('keeps pushed notifications and resets loading when the load fails', async () => {
    signalR.notifications.set([notification('pushed', '2026-01-02T00:00:00Z')]);

    const init = service.init();
    httpMock
      .expectOne((req) => req.url === '/api/v1/notifications')
      .flush('boom', { status: 500, statusText: 'Server Error' });
    await init;

    expect(service.loading()).toBe(false);
    expect(service.notifications().map((item) => item.id)).toEqual(['pushed']);
    // 失败要能被界面看到，否则空列表与"没有通知"无从区分。
    expect(service.loadFailed()).toBe(true);

    const remount = service.init();
    httpMock.expectOne('/api/v1/notifications?limit=50').flush(page());
    await remount;
    expect(service.loadFailed()).toBe(false);
  });

  it('clears the failure once a retry succeeds', async () => {
    const failed = service.loadNotifications();
    httpMock
      .expectOne((req) => req.url === '/api/v1/notifications')
      .flush('boom', { status: 500, statusText: 'Server Error' });
    await failed;
    expect(service.loadFailed()).toBe(true);

    const retry = service.loadNotifications();
    // 重试进行中不再显示失败，界面应回到加载态。
    expect(service.loadFailed()).toBe(false);
    httpMock
      .expectOne((req) => req.url === '/api/v1/notifications')
      .flush(page(notification('n-1', '2026-01-01T00:00:00Z')));
    await retry;

    expect(service.loadFailed()).toBe(false);
    expect(service.notifications().map((item) => item.id)).toEqual(['n-1']);

    const remount = service.init();
    httpMock.expectNone('/api/v1/notifications?limit=50');
    await remount;
  });

  it('keeps a stale failure off the new subject on a mid-request switch', async () => {
    const load = service.loadNotifications();
    const request = httpMock.expectOne((req) => req.url === '/api/v1/notifications');

    await signalR.reset();
    request.flush('boom', { status: 500, statusText: 'Server Error' });
    await load;

    // 上一个用户的请求失败了，不能在下一个人的铃铛里显示"加载失败"。
    expect(service.loadFailed()).toBe(false);
  });

  it("keeps the new subject's loading state when the old subject's request settles late", async () => {
    const loadA = service.loadNotifications();
    await signalR.reset();
    const loadB = service.loadNotifications();
    const [requestA, requestB] = httpMock.match((req) => req.url === '/api/v1/notifications');

    // A 的请求在 B 加载途中结束：它的 finally 不能替 B 关掉加载状态。
    requestA.flush(page());
    await loadA;
    expect(service.loading()).toBe(true);

    requestB.flush(page());
    await loadB;
    expect(service.loading()).toBe(false);
  });

  // 键与后端 AppNotificationTypes 的值逐字对应；大小写不同、未登记或与对象原型同名的类型都落到兜底图标
  it('maps notification types to icons case-sensitively and falls back for anything else', () => {
    //#if (LocalIdentity)
    expect(service.getIcon('Security')).toBe('lucideShieldAlert');
    //#endif
    expect(service.getIcon('security')).toBe('lucideInfo');
    expect(service.getIcon('System')).toBe('lucideInfo');
    expect(service.getIcon('toString')).toBe('lucideInfo');
  });

  it('exports every icon getIcon can return so consumers register them as one set', () => {
    for (const type of ['System', 'Security', 'security', 'Unknown', 'toString']) {
      const name = service.getIcon(type);
      expect(NOTIFICATION_ICONS[name], name).toEqual(expect.stringContaining('<svg'));
    }
  });
});
