import { HttpClient } from '@angular/common/http';
import { Injectable, effect, inject, signal, untracked } from '@angular/core';
// prettier-ignore
import {
  lucideInfo,
  //#if (LocalIdentity)
  lucideShieldAlert,
  //#endif
} from '@ng-icons/lucide';
import { lastValueFrom } from 'rxjs';

import { NotificationOutputDto } from '../../shared/dtos/notification.dto';
import { PagedResultDto } from '../../shared/dtos/paged-result.dto';
import { NotificationAlertService } from './notification-alert-service';
import { SignalRService } from './signalr-service';

/** 一个图标：键是 lucide 图标名，值是图标数据，用简写 `{ lucideXxx }` 写出，名称与数据同源。 */
type NotificationIcon = Readonly<Record<string, string>>;

/**
 * 各通知类型的图标。键必须与后端 `AppNotificationTypes` 的值完全一致（区分大小写），新增类型时在这里补一行；
 * 没登记的（包括默认的系统通知）用兜底图标。
 */
// prettier-ignore
const TYPE_ICONS: Readonly<Record<string, NotificationIcon>> = {
  //#if (LocalIdentity)
  Security: { lucideShieldAlert },
  //#endif
};

const FALLBACK_ICON: NotificationIcon = { lucideInfo };
const DEFAULT_HISTORY_LIMIT = 50;

/**
 * `getIcon` 可能返回的全部图标，由上面的映射与兜底派生。显示通知图标的组件在自己的
 * `provideIcons({ ...NOTIFICATION_ICONS, ... })` 里整组注册：漏注册的图标只在控制台警告、渲染为空。
 */
export const NOTIFICATION_ICONS: NotificationIcon = Object.assign(
  {},
  FALLBACK_ICON,
  ...Object.values(TYPE_ICONS),
);

/** 通知管理：通知列表与已读（HTTP）+ SignalR 实时推送桥接。 */
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly signalR = inject(SignalRService);
  private loadedGeneration: number | undefined;
  private historyRead: { generation: number; promise: Promise<void> } | undefined;

  /** 通知列表（与 SignalR 推送共享同一信号）。 */
  readonly notifications = this.signalR.notifications;

  readonly unreadCount = this.signalR.unreadCount;

  /** 实时推送到达的通知（铃铛据此播提醒动画与读屏播报）。 */
  readonly pushed$ = this.signalR.notificationPushed$;

  readonly loading = signal(false);

  /**
   * 最近一次加载历史失败。界面据此区分"没有通知"与"没加载出来"，并提供重试；
   * 已经推送到的通知不受影响，仍然显示。
   */
  readonly loadFailed = signal(false);

  constructor() {
    // 页面内提醒随通知中心一起开始监听推送
    inject(NotificationAlertService);
    this.rereadHistoryAfterReconnect();
  }

  /** 初始化：加载历史通知 + 连接 SignalR。 */
  async init(): Promise<void> {
    const generation = this.signalR.authGeneration;

    if (this.loadedGeneration !== generation) {
      await this.loadNotifications();
    }

    // 加载期间主体已切换：这一轮属于上一个用户，不再建连，否则连接会以上一个人的身份被复用。
    if (!this.signalR.isCurrentGeneration(generation)) {
      return;
    }

    await this.signalR.connect();
  }

  /** 加载最近的历史通知；`limit` 取值 1–100（后端越界返回 400），默认 50。 */
  loadNotifications(limit = DEFAULT_HISTORY_LIMIT): Promise<void> {
    // 记下发起请求时的认证代际：请求在途时登出/换人登录，响应回来仍会写同一个
    // 共享 signal——那就是把上一个用户的历史通知落到下一个人的界面上。
    const generation = this.signalR.authGeneration;
    if (limit !== DEFAULT_HISTORY_LIMIT) return this.readHistory(limit, generation);
    if (this.historyRead?.generation === generation) return this.historyRead.promise;

    const promise = this.readHistory(limit, generation).finally(() => {
      if (this.historyRead?.promise === promise) this.historyRead = undefined;
    });
    this.historyRead = { generation, promise };
    return promise;
  }

  private async readHistory(limit: number, generation: number): Promise<void> {
    this.loading.set(true);
    this.loadFailed.set(false);
    try {
      const page = await lastValueFrom(
        this.http.get<PagedResultDto<NotificationOutputDto>>('/api/v1/notifications', {
          params: { limit: limit.toString() },
        }),
      );

      const incoming = page?.items ?? [];
      // 合并 SignalR 已推送但不在历史中的通知
      const pushed = this.signalR.notifications();
      const merged = [...incoming];
      for (const n of pushed) {
        if (!merged.some((m) => m.id === n.id)) {
          merged.unshift(n);
        }
      }
      merged.sort(
        (a, b) => new Date(b.creationTime).getTime() - new Date(a.creationTime).getTime(),
      );

      if (!this.signalR.isCurrentGeneration(generation)) {
        return;
      }

      this.signalR.notifications.set(merged);
      if (limit === DEFAULT_HISTORY_LIMIT) this.loadedGeneration = generation;
    } catch (err) {
      console.error('[NotificationService] Load failed:', err);
      // 主体已切换：这次失败属于上一个用户，不能标到下一个人的界面上。
      if (this.signalR.isCurrentGeneration(generation)) {
        this.loadFailed.set(true);
      }
    } finally {
      // 同理：旧主体的请求结束时，新主体的加载可能正在进行，不能替它关掉加载状态。
      if (this.signalR.isCurrentGeneration(generation)) {
        this.loading.set(false);
      }
    }
  }

  /** 断线期间到达的通知不会补推，恢复连接后重读一次历史；只更新列表与未读数，不提醒。 */
  private rereadHistoryAfterReconnect(): void {
    let interrupted = false;
    effect(() => {
      const status = this.signalR.connectionStatus();
      if (interrupted && status === 'connected') untracked(() => void this.loadNotifications());
      interrupted = status === 'reconnecting';
    });
  }

  async markAsRead(notificationId: string): Promise<void> {
    const generation = this.signalR.authGeneration;
    await lastValueFrom(this.http.put(`/api/v1/notifications/${notificationId}/read`, {}));

    if (!this.signalR.isCurrentGeneration(generation)) {
      return;
    }

    this.signalR.notifications.update((list) =>
      list.map((n) => (n.id === notificationId ? { ...n, isRead: true } : n)),
    );
  }

  /**
   * 全部标记已读。写操作失败时抛出（拦截器已归一化为 ApplicationHttpError），
   * 由调用方决定反馈方式；本地状态只在成功后更新。
   */
  async markAllAsRead(): Promise<void> {
    const generation = this.signalR.authGeneration;
    await lastValueFrom(this.http.put('/api/v1/notifications/read-all', {}));

    if (!this.signalR.isCurrentGeneration(generation)) {
      return;
    }

    this.signalR.notifications.update((list) => list.map((n) => ({ ...n, isRead: true })));
  }

  /** 清空全部通知（持久删除）。 */
  async clearAll(): Promise<void> {
    const generation = this.signalR.authGeneration;
    await lastValueFrom(this.http.delete('/api/v1/notifications'));

    // A 的 clearAll 在途、B 登录并加载完自己的列表，这一句会把 B 的列表清空。
    if (!this.signalR.isCurrentGeneration(generation)) {
      return;
    }

    this.signalR.notifications.set([]);
  }

  /** 删除单条通知（持久删除）。 */
  async clearOne(notificationId: string): Promise<void> {
    const generation = this.signalR.authGeneration;
    await lastValueFrom(this.http.delete(`/api/v1/notifications/${notificationId}`));

    if (!this.signalR.isCurrentGeneration(generation)) {
      return;
    }

    this.signalR.notifications.update((list) => list.filter((n) => n.id !== notificationId));
  }

  /** 通知类型图标（lucide 图标名；仅区分形状，颜色统一由视图控制）。 */
  getIcon(type: string): string {
    const icon = Object.hasOwn(TYPE_ICONS, type) ? TYPE_ICONS[type] : FALLBACK_ICON;
    return Object.keys(icon)[0];
  }
}
