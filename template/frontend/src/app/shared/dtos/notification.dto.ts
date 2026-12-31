/** 通知级别，对应后端 `NotificationUrgency`：跟随通知类型登记，紧急通知另有提示音与桌面通知。 */
export type NotificationUrgency = 'normal' | 'urgent';

/** 通知 DTO，对应后端 `Leistd.Notifications.Dtos.NotificationOutputDto`（类型为字符串）。 */
export interface NotificationOutputDto {
  id: string;
  title: string;
  content?: string;
  type: string;
  urgency: NotificationUrgency;
  link?: string;
  icon?: string;
  isRead: boolean;
  creationTime: string;
  relatedEntityId?: string;
  relatedEntityType?: string;
}
