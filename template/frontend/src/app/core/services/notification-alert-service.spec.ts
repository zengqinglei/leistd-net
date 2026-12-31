//#if (IncludeNotifications)
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of, Subject } from 'rxjs';

import { NotificationOutputDto } from '../../shared/dtos/notification.dto';
import { SettingService } from '../settings/setting-service';
import { SettingOutputDto } from '../settings/setting.dto';
import { NotificationAlertService } from './notification-alert-service';
import { SignalRService } from './signalr-service';

/** 捕获桌面通知：静态 `permission` 与构造参数。 */
class NotificationStub {
  static permission: NotificationPermission = 'granted';
  static shown: NotificationStub[] = [];
  onclick: (() => void) | null = null;
  readonly close = vi.fn();

  constructor(
    readonly title: string,
    readonly options?: NotificationOptions,
  ) {
    // 空标题是支持性探测
    if (title) NotificationStub.shown.push(this);
  }
}

class AudioContextStub {
  static tones: number[] = [];
  readonly state = 'running';
  readonly currentTime = 0;
  readonly destination = {};

  createOscillator() {
    const oscillator = {
      frequency: { value: 0 },
      connect: (node: unknown) => node,
      start: () => AudioContextStub.tones.push(oscillator.frequency.value),
      stop: () => undefined,
    };
    return oscillator;
  }

  createGain() {
    return {
      gain: {
        setValueAtTime: () => undefined,
        linearRampToValueAtTime: () => undefined,
        exponentialRampToValueAtTime: () => undefined,
      },
      connect: (node: unknown) => node,
    };
  }
}

describe('NotificationAlertService', () => {
  const realSetTimeout = setTimeout;
  let pushed: Subject<NotificationOutputDto>;
  let enabled: { sound: boolean; desktop: boolean };
  let navigate: ReturnType<typeof vi.fn>;
  let service: NotificationAlertService;

  const settings = vi.fn((_silent?: boolean) =>
    of(
      [
        { name: 'Notifications.Alerts.Sound', defaultValue: String(enabled.sound) },
        { name: 'Notifications.Alerts.Desktop', defaultValue: String(enabled.desktop) },
      ].map((setting) => ({ ...setting, userValue: null, tenantValue: null }) as SettingOutputDto),
    ),
  );

  const notification = (title: string, urgency: 'normal' | 'urgent' = 'urgent') =>
    ({ id: title, title, urgency, link: '/workspace' }) as NotificationOutputDto;

  /** 提醒经 Web Locks 异步取得：应出现的结果用 `expect.poll` 等，断言"没有发生"时让出一段真实时间。 */
  const settle = () => new Promise<void>((resolve) => realSetTimeout(resolve, 50));
  const alertHeld = async () =>
    (await navigator.locks.query()).held!.some((lock) => lock.name === 'app-notification-alert');
  const titles = () => NotificationStub.shown.map((item) => item.title);

  beforeEach(() => {
    vi.stubGlobal('Notification', NotificationStub);
    vi.stubGlobal('AudioContext', AudioContextStub);
    NotificationStub.permission = 'granted';
    NotificationStub.shown = [];
    AudioContextStub.tones = [];
    vi.spyOn(document, 'hasFocus').mockReturnValue(false);
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    pushed = new Subject();
    enabled = { sound: true, desktop: true };
    navigate = vi.fn().mockResolvedValue(true);
    TestBed.configureTestingModule({
      providers: [
        { provide: SignalRService, useValue: { notificationPushed$: pushed } },
        {
          provide: SettingService,
          useValue: { getSettings: settings, getForCurrentUser: settings },
        },
        { provide: Router, useValue: { navigateByUrl: navigate } },
      ],
    });
    service = TestBed.inject(NotificationAlertService);
    document.dispatchEvent(new MouseEvent('click'));
  });

  afterEach(async () => {
    // 走完静默期，把提醒锁交还给下一条用例
    await vi.advanceTimersByTimeAsync(10_000);
    await expect.poll(alertHeld).toBe(false);
    vi.useRealTimers();
  });

  it('stays quiet for a normal notification', async () => {
    pushed.next(notification('Report ready', 'normal'));
    await settle();

    expect(AudioContextStub.tones).toEqual([]);
    expect(titles()).toEqual([]);
  });

  it('plays two tones and shows a silent desktop notification that opens the link', async () => {
    pushed.next(notification('New device'));
    await expect.poll(titles).toEqual(['New device']);

    expect(AudioContextStub.tones).toEqual([660, 880]);
    // 后台读取：登录失效也不把页面带走
    expect(settings).toHaveBeenLastCalledWith(true);
    expect(NotificationStub.shown[0].options).toEqual({ tag: 'app-notification', silent: true });

    NotificationStub.shown[0].onclick!();
    expect(navigate).toHaveBeenCalledWith('/workspace');
    expect(NotificationStub.shown[0].close).toHaveBeenCalled();
  });

  it('keeps one alert across tabs for ten seconds and replaces the desktop notification', async () => {
    const otherTab = TestBed.runInInjectionContext(() => new NotificationAlertService());
    expect(otherTab).not.toBe(service);
    document.dispatchEvent(new MouseEvent('click'));

    pushed.next(notification('First'));
    await expect.poll(titles).toEqual(['First']);
    pushed.next(notification('Second'));
    await expect.poll(titles).toEqual(['First', 'Second']);

    expect(AudioContextStub.tones).toEqual([660, 880]);

    await vi.advanceTimersByTimeAsync(10_000);
    await expect.poll(alertHeld).toBe(false);
    pushed.next(notification('Third'));
    await expect.poll(titles).toEqual(['First', 'Second', 'Third']);

    expect(AudioContextStub.tones).toEqual([660, 880, 660, 880]);
  });

  it('only plays the sound while any tab of the app has focus', async () => {
    let release!: () => void;
    const held = new Promise<void>((resolve) => (release = resolve));
    const focusedTab = navigator.locks.request(
      'app-notification-focus',
      { mode: 'shared' },
      () => held,
    );

    pushed.next(notification('New device'));
    await expect.poll(() => AudioContextStub.tones).toEqual([660, 880]);
    await settle();

    expect(titles()).toEqual([]);
    release();
    await focusedTab;
  });

  it('follows the account switches', async () => {
    enabled = { sound: false, desktop: false };

    pushed.next(notification('New device'));
    await settle();

    expect(AudioContextStub.tones).toEqual([]);
    expect(titles()).toEqual([]);
  });

  it('reports the desktop notification as unsupported where the constructor throws', () => {
    vi.stubGlobal(
      'Notification',
      class {
        static permission: NotificationPermission = 'default';
        constructor() {
          throw new TypeError('Illegal constructor');
        }
      },
    );

    const mobile = TestBed.runInInjectionContext(() => new NotificationAlertService());

    expect(mobile.permission()).toBe('unsupported');
  });
});
//#endif
