import { DOCUMENT } from '@angular/common';
import { DestroyRef, Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { filter, firstValueFrom, fromEvent, merge } from 'rxjs';

import { NotificationOutputDto } from '../../shared/dtos/notification.dto';
import { SettingService } from '../settings/setting-service';
import { SETTINGS } from '../settings/setting.constants';
import { SettingOutputDto } from '../settings/setting.dto';
import { SignalRService } from './signalr-service';

/** 本浏览器的桌面通知授权；`unsupported` 为构造函数不可用（多数手机浏览器），设置页不显示桌面通知。 */
export type DesktopPermission = NotificationPermission | 'unsupported';

/** 多标签页里由持有它的一个提醒；持有 {@link QUIET_MS}，同时起限频作用。 */
const ALERT_LOCK = 'app-notification-alert';
/** 持有焦点的标签页以共享方式持有，其他标签页据此判断用户是否正在看本应用。 */
const FOCUS_LOCK = 'app-notification-focus';
/** 桌面通知的固定标签：新的替换旧的，不堆叠。 */
const DESKTOP_TAG = 'app-notification';
const QUIET_MS = 10_000;
/** 还出不了声的标签页晚一步抢提醒权，让能出声的标签页先拿到。 */
const SILENT_TAB_DELAY_MS = 150;

const delay = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

/**
 * 紧急通知的页面外提醒：提示音与桌面通知，按账号设置开关。只响应实时推送，读取历史列表与断线重连后的补读不提醒。
 *
 * 多个标签页只提醒一次，10 秒内再到的不重复响，桌面通知换成最新一条。桌面通知只在本应用没有任何标签页
 * 持有焦点时弹出。提示音要等用户在页面上操作过一次，此前静默跳过。
 */
@Injectable({ providedIn: 'root' })
export class NotificationAlertService {
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);
  private readonly settingService = inject(SettingService);
  private readonly permissionState = signal(readPermission());

  readonly permission = this.permissionState.asReadonly();

  private audio: AudioContext | undefined;
  /** 本标签页正持有提醒权（10 秒静默期内）。 */
  private leading = false;
  private releaseFocus: (() => void) | undefined;

  constructor() {
    inject(SignalRService)
      .notificationPushed$.pipe(
        filter((notification) => notification.urgency === 'urgent'),
        takeUntilDestroyed(),
      )
      .subscribe((notification) => void this.alert(notification));
    this.unlockSoundOnInteraction();
    this.trackFocus();
  }

  /** 申请浏览器授权；须在用户点击的处理里直接调用。 */
  async requestPermission(): Promise<void> {
    if (this.permissionState() === 'unsupported') return;
    await Notification.requestPermission();
    this.permissionState.set(readPermission());
  }

  private async alert(notification: NotificationOutputDto): Promise<void> {
    if (this.leading) {
      // 静默期内不再响，只把桌面通知换成最新一条
      if ((await this.readAlertSettings()).desktop) await this.showDesktop(notification);
      return;
    }

    const locks = this.document.defaultView?.navigator.locks;
    if (!locks) {
      // 非安全上下文没有 Web Locks，也弹不了桌面通知：各标签页各自限频
      await this.lead(notification);
      return;
    }

    if (this.audio?.state !== 'running') await delay(SILENT_TAB_DELAY_MS);
    await locks.request(ALERT_LOCK, { ifAvailable: true }, async (lock) => {
      if (lock) await this.lead(notification);
    });
  }

  private async lead(notification: NotificationOutputDto): Promise<void> {
    this.leading = true;
    const quiet = delay(QUIET_MS);
    try {
      const settings = await this.readAlertSettings();
      if (settings.sound) this.playSound();
      if (settings.desktop) await this.showDesktop(notification);
      await quiet;
    } finally {
      this.leading = false;
    }
  }

  /** 提醒时才读当前值：开关跟账号走，可能刚在别处改过。读不到时这次不提醒。 */
  private async readAlertSettings(): Promise<{ sound: boolean; desktop: boolean }> {
    let settings: SettingOutputDto[] = [];
    try {
      //#if (TenantWorkspace)
      settings = await firstValueFrom(this.settingService.getForCurrentUser(true));
      //#else
      settings = await firstValueFrom(this.settingService.getSettings(true));
      //#endif
    } catch {
      // 提醒是附带动作，铃铛与通知列表照常
    }
    const isOn = (name: string) => {
      const setting = settings.find((item) => item.name === name);
      return (setting?.userValue ?? setting?.tenantValue ?? setting?.defaultValue) === 'true';
    };
    return {
      sound: isOn(SETTINGS.notificationAlerts.sound),
      desktop: isOn(SETTINGS.notificationAlerts.desktop),
    };
  }

  /** 两个轻短音（660 与 880 Hz，共约 0.3 秒）。 */
  private playSound(): void {
    const audio = this.audio;
    if (audio?.state !== 'running') return;
    for (const [frequency, offset] of [
      [660, 0],
      [880, 0.13],
    ]) {
      const oscillator = audio.createOscillator();
      const gain = audio.createGain();
      const start = audio.currentTime + offset;
      oscillator.frequency.value = frequency;
      gain.gain.setValueAtTime(0, start);
      gain.gain.linearRampToValueAtTime(0.09, start + 0.015);
      gain.gain.exponentialRampToValueAtTime(0.0001, start + 0.18);
      oscillator.connect(gain).connect(audio.destination);
      oscillator.start(start);
      oscillator.stop(start + 0.2);
    }
  }

  private async showDesktop(notification: NotificationOutputDto): Promise<void> {
    this.permissionState.set(readPermission());
    if (this.permissionState() !== 'granted' || (await this.isAppFocused())) return;

    let popup: Notification;
    try {
      // 只写标题；声音只由提示音开关决定
      popup = new Notification(notification.title, { tag: DESKTOP_TAG, silent: true });
    } catch {
      // 多数手机浏览器授权后构造函数仍不可用
      this.permissionState.set('unsupported');
      return;
    }
    popup.onclick = () => {
      this.document.defaultView?.focus();
      popup.close();
      if (notification.link) void this.router.navigateByUrl(notification.link);
    };
  }

  private async isAppFocused(): Promise<boolean> {
    if (this.document.hasFocus()) return true;
    const state = await this.document.defaultView?.navigator.locks?.query();
    return state?.held?.some((lock) => lock.name === FOCUS_LOCK) ?? false;
  }

  /**
   * 浏览器只允许用户操作过的页面出声：首次点击或按键时建立音频上下文。用 `click` 不用 `pointerdown`：
   * 触屏的激活在抬起时才算数。
   */
  private unlockSoundOnInteraction(): void {
    if (typeof AudioContext !== 'function') return;
    merge(
      fromEvent(this.document, 'click', { capture: true }),
      fromEvent(this.document, 'keydown', { capture: true }),
    )
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        this.audio ??= new AudioContext();
        if (this.audio.state !== 'running') void this.audio.resume();
      });
  }

  private trackFocus(): void {
    const view = this.document.defaultView;
    if (!view) return;

    const hold = () => {
      const locks = view.navigator.locks;
      if (!locks || this.releaseFocus) return;
      const released = new Promise<void>((resolve) => (this.releaseFocus = resolve));
      void locks.request(FOCUS_LOCK, { mode: 'shared' }, () => released);
    };
    const release = () => {
      this.releaseFocus?.();
      this.releaseFocus = undefined;
    };
    fromEvent(view, 'focus')
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        // 用户可能刚在浏览器设置里改了授权
        if (this.permissionState() !== 'unsupported') this.permissionState.set(readPermission());
        hold();
      });
    fromEvent(view, 'blur').pipe(takeUntilDestroyed()).subscribe(release);
    inject(DestroyRef).onDestroy(release);
    if (this.document.hasFocus()) hold();
  }
}

function readPermission(): DesktopPermission {
  if (typeof Notification !== 'function') return 'unsupported';
  if (Notification.permission === 'granted') return 'granted';
  try {
    // 未授权时构造不会弹窗；手机浏览器在这里抛 TypeError
    new Notification('').close();
  } catch {
    return 'unsupported';
  }
  return Notification.permission;
}
