import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  TemplateRef,
} from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective, TranslocoService, translateObjectSignal } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideCircleCheck, lucideCircleX } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmSelectImports } from '@spartan-ng/helm/select';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { HlmTooltipImports } from '@spartan-ng/helm/tooltip';

//#if (IncludeLocalization)
import { textAt } from '../../../../../../core/i18n/translation-text';
//#endif
import { LayoutService } from '../../../../../../core/services/layout-service';
import { NotificationAlertService } from '../../../../../../core/services/notification-alert-service';
import { SETTINGS } from '../../../../../../core/settings/setting.constants';
import { SettingOutputDto } from '../../../../../../core/settings/setting.dto';
import { InfoHint } from '../../../../../../shared/components/info-hint/info-hint';
import { TruncatedTooltip } from '../../../../../../shared/directives/truncated-tooltip';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import { NOTIFICATION_CHANNEL_REQUIREMENTS } from '../../../../setting-choices';
import { RowState, SettingRowContext } from '../../../../settings-page-state';
import { SettingSectionHeading } from '../setting-section-heading/setting-section-heading';

/** 通知偏好的分组标识，与后端 `SettingConstant.Groups.Notifications` 一致。 */
export const NOTIFICATION_GROUP = 'Notifications';

/**
 * 设置名约定：`Notifications.{类型}.{渠道}` 是一种组合，`Notifications.Channels.{渠道}` 是外部渠道总开关，
 * `Notifications.Alerts.{方式}` 是提醒方式。按名称解析，不另列类型与渠道清单。
 */
const NOTIFICATION_SETTING_NAME = /^Notifications\.([^.]+)\.([^.]+)$/;

/** 一个渠道上的设置。 */
export interface NotificationChannelSetting {
  channel: string;
  setting: SettingOutputDto;
}

export interface NotificationSettingsPartition {
  /** 外部渠道总开关。 */
  channels: NotificationChannelSetting[];
  /** 每类通知在各渠道上的选择；类型与渠道都按下发顺序。 */
  types: { type: string; choices: NotificationChannelSetting[] }[];
  alerts: SettingOutputDto[];
  /** 不符合命名约定的设置，照常按普通行渲染。 */
  others: SettingOutputDto[];
}

export function partitionNotificationSettings(
  settings: readonly SettingOutputDto[],
): NotificationSettingsPartition {
  const channels: NotificationChannelSetting[] = [];
  const types = new Map<string, NotificationChannelSetting[]>();
  const alerts: SettingOutputDto[] = [];
  const others: SettingOutputDto[] = [];
  for (const setting of settings) {
    const [, middle, last] = NOTIFICATION_SETTING_NAME.exec(setting.name) ?? [];
    if (middle === undefined) {
      others.push(setting);
    } else if (middle === 'Channels') {
      channels.push({ channel: last, setting });
    } else if (middle === 'Alerts') {
      alerts.push(setting);
    } else {
      types.set(middle, [...(types.get(middle) ?? []), { channel: last, setting }]);
    }
  }
  return {
    channels,
    types: [...types].map(([type, choices]) => ({ type, choices })),
    alerts,
    others,
  };
}

/** 行的读写：取值、写入队列与行状态都在设置区块里。 */
export interface NotificationSettingsEditor {
  /** 开关此刻的取值（含未落定的写入）。 */
  isOn(setting: SettingOutputDto): boolean;
  set(setting: SettingOutputDto, on: boolean): void;
  stateOf(setting: SettingOutputDto): RowState | undefined;
  /** 本层是否覆盖了默认值。 */
  isOverridden(setting: SettingOutputDto): boolean;
  restore(setting: SettingOutputDto): void;
}

interface TypeRow {
  type: string;
  id: string;
  title: string;
  hint: string;
  choices: NotificationChannelSetting[];
  options: { channel: string; label: string; locked: boolean }[];
  selected: string[];
  summary: string;
  state: RowState | undefined;
  /** 默认选择的文字；本层没有覆盖时为空串（不出“恢复默认”）。 */
  restoreValue: string;
}

/**
 * 下拉的选中项：集合没变时沿用原数组，新勾选的追加在末尾。下拉展开时数组引用一变，键盘当前项就跳到末项，
 * 而写入完成会刷新设置快照。
 */
function keepOrder(previous: string[] | undefined, selected: string[]): string[] {
  if (!previous) return selected;
  const kept = previous.filter((channel) => selected.includes(channel));
  const added = selected.filter((channel) => !previous.includes(channel));
  return added.length === 0 && kept.length === previous.length ? previous : [...kept, ...added];
}

/**
 * 「通知」分组：接收渠道（外部渠道总开关）、通知类型（每类一行，多选渠道）、提醒方式三节。
 *
 * 一行多选背后仍是各组合各一个布尔设置，勾选哪个写哪个。下拉只列打开且可用的渠道（必达组合照常列出），
 * 不列出的组合不改写，渠道重新打开即恢复原选择。渠道的前提条件见 `NOTIFICATION_CHANNEL_REQUIREMENTS`。
 * 类型与渠道的名称、说明取词条 `settings.notifications.types.{类型}` 与
 * `settings.notifications.channels.{渠道}`，没有词条时写原名。
 */
@Component({
  selector: 'app-notification-settings',
  // prettier-ignore
  imports: [
    NgIcon,
    NgTemplateOutlet,
    HlmButton,
    HlmSpinner,
    ...HlmFieldImports,
    ...HlmSelectImports,
    ...HlmTooltipImports,
    InfoHint,
    SettingSectionHeading,
    TruncatedTooltip,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucideCircleCheck, lucideCircleX })],
  templateUrl: './notification-settings.html',
  host: { class: 'flex flex-col gap-10' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class NotificationSettings {
  private readonly alertService = inject(NotificationAlertService);
  private readonly layoutService = inject(LayoutService);
  /** 有前提条件的渠道及其当前是否具备。 */
  private readonly requirements = new Map(
    Object.entries(NOTIFICATION_CHANNEL_REQUIREMENTS).map(([channel, requirement]) => [
      channel,
      { ...requirement!, met: requirement!.available() },
    ]),
  );
  //#if (IncludeLocalization)
  private readonly transloco = inject(TranslocoService);
  private readonly words = translateObjectSignal(
    'settings.notifications',
    {},
    { scope: 'settings' },
  );
  //#else
  protected readonly t = englishText(ENGLISH);
  //#endif

  readonly partition = input.required<NotificationSettingsPartition>();
  readonly rowTemplate = input.required<TemplateRef<SettingRowContext>>();
  readonly editor = input.required<NotificationSettingsEditor>();

  protected readonly channelRows = computed<SettingRowContext[]>(() =>
    this.partition().channels.map(({ channel, setting }): SettingRowContext => {
      const row = { $implicit: { ...setting, displayName: this.channelName(channel) } };
      const requirement = this.requirements.get(channel);
      if (!requirement || requirement.met()) {
        return row;
      }
      return {
        ...row,
        disabled: true,
        action: {
          label: this.text(requirement.label),
          link: this.layoutService.scopePath(requirement.route),
        },
      };
    }),
  );

  private readonly currentTypeRows = computed<TypeRow[]>(() => {
    const editor = this.editor();
    const closed = new Set(
      this.partition()
        .channels.filter(({ setting }) => !editor.isOn(setting))
        .map(({ channel }) => channel),
    );
    const unavailable = new Set(
      [...this.requirements].filter(([, { met }]) => !met()).map(([channel]) => channel),
    );
    return this.partition().types.map(({ type, choices: all }): TypeRow => {
      // 必达组合不受渠道总开关影响，仍会投递，照常列出
      const choices = all.filter(
        ({ channel, setting }) =>
          !unavailable.has(channel) && (setting.isReadOnly || !closed.has(channel)),
      );
      const selected = choices.filter(({ setting }) => editor.isOn(setting));
      const locked = choices.filter(({ setting }) => setting.isReadOnly);
      const defaults = this.channelNames(
        choices.filter(({ setting }) => (setting.tenantValue ?? setting.defaultValue) === 'true'),
      );
      const states = choices.flatMap(({ setting }) => editor.stateOf(setting) ?? []);
      return {
        type,
        id: `notification-type-${type}`,
        title: this.word(`types.${type}.title`) ?? type,
        hint: [
          this.word(`types.${type}.description`),
          locked.length > 0
            ? this.text('settings.notifications.mandatory', {
                channels: this.channelNames(locked),
              })
            : '',
          this.text('settings.defaultValue', { value: defaults }),
        ]
          .filter(Boolean)
          .join('\n'),
        choices,
        options: choices.map(({ channel, setting }) => ({
          channel,
          label: this.channelName(channel),
          locked: setting.isReadOnly === true,
        })),
        selected: selected.map(({ channel }) => channel),
        summary: selected.length > 0 ? this.channelNames(selected) : '',
        // 一行里有任一项失败就报失败，其次才是保存中、已保存
        state: (['error', 'saving', 'saved'] as const)
          .map((status) => states.find((state) => state.status === status))
          .find((state) => state !== undefined),
        restoreValue: choices.some(
          ({ setting }) => !setting.isReadOnly && editor.isOverridden(setting),
        )
          ? defaults
          : '',
      };
    });
  });

  protected readonly typeRows = linkedSignal<TypeRow[], TypeRow[]>({
    source: this.currentTypeRows,
    computation: (rows, previous) =>
      rows.map((row) => ({
        ...row,
        selected: keepOrder(
          previous?.value.find(({ type }) => type === row.type)?.selected,
          row.selected,
        ),
      })),
  });

  protected readonly alertRows = computed<SettingRowContext[]>(() => {
    const permission = this.alertService.permission();
    return this.partition().alerts.flatMap((setting): SettingRowContext[] => {
      if (setting.name !== SETTINGS.notificationAlerts.desktop) {
        return [{ $implicit: setting }];
      }
      if (permission === 'unsupported') {
        return [];
      }
      const on = this.editor().isOn(setting);
      const request = () => void this.alertService.requestPermission();
      return [
        {
          $implicit: setting,
          status:
            on && permission === 'denied'
              ? { text: this.text('settings.notifications.blocked'), warning: true }
              : undefined,
          action:
            on && permission === 'default'
              ? { label: this.text('settings.notifications.allowBrowser'), run: request }
              : undefined,
          toggled: (checked) => {
            if (checked) request();
          },
        },
      ];
    });
  });

  protected readonly channelLabel = (value: unknown): string => this.channelName(String(value));

  /** 只写有变化的组合；必达组合不可写。 */
  protected select(row: TypeRow, value: unknown): void {
    const chosen = new Set(Array.isArray(value) ? (value as string[]) : []);
    const editor = this.editor();
    for (const { channel, setting } of row.choices) {
      if (!setting.isReadOnly && editor.isOn(setting) !== chosen.has(channel)) {
        editor.set(setting, chosen.has(channel));
      }
    }
  }

  protected restore(row: TypeRow): void {
    const editor = this.editor();
    for (const { setting } of row.choices) {
      if (!setting.isReadOnly && editor.isOverridden(setting)) {
        editor.restore(setting);
      }
    }
  }

  private channelName(channel: string): string {
    return this.word(`channels.${channel}`) ?? channel;
  }

  private channelNames(choices: readonly NotificationChannelSetting[]): string {
    if (choices.length === 0) {
      return this.text('settings.notifications.none');
    }
    return choices
      .map(({ channel }) => this.channelName(channel))
      .join(this.text('settings.notifications.separator'));
  }

  /** `settings.notifications` 下的一条词条；没有时为 `undefined`。 */
  private word(path: string): string | undefined {
    //#if (IncludeLocalization)
    return textAt(this.words(), path);
    //#else
    const key = `settings.notifications.${path}`;
    const text = this.t(key);
    return text === key ? undefined : text;
    //#endif
  }

  private text(key: string, params?: object): string {
    //#if (IncludeLocalization)
    // 读一次词条信号：切换语言时让计算属性重新取词
    this.words();
    return this.transloco.translate(key, params as Record<string, unknown> | undefined);
    //#else
    return this.t(key, params);
    //#endif
  }
}
//#if (!IncludeLocalization)

const ENGLISH: Record<string, string> = {
  'settings.defaultValue': 'Default: {{value}}',
  'settings.restore': 'Reset to default',
  'settings.restoreTo': 'Reset to default: {{value}}',
  'settings.saving': 'Saving…',
  'settings.saved': 'Saved',
  'settings.hintLabel': 'About {{name}}',
  'settings.notifications.sections.channels.title': 'Delivery channels',
  'settings.notifications.sections.channels.hint':
    'Turning a channel off stops it for every notification except mandatory ones. Your choices below are kept',
  'settings.notifications.sections.types.title': 'Notification types',
  'settings.notifications.sections.types.hint':
    'Choose where each kind of notification reaches you',
  'settings.notifications.sections.alerts.title': 'Alerts',
  'settings.notifications.sections.alerts.hint':
    'Only for urgent notifications. These switches follow your account; browser permission applies to this browser only',
  'settings.notifications.types.System.title': 'System notifications',
  'settings.notifications.types.System.description': 'Messages from the system',
  //#if (LocalIdentity)
  'settings.notifications.types.Security.title': 'Security alerts',
  'settings.notifications.types.Security.description':
    'New devices, password and two-factor changes, account lockouts',
  //#endif
  'settings.notifications.channels.InApp': 'In-app',
  'settings.notifications.channels.Email': 'Email',
  'settings.notifications.separator': ', ',
  'settings.notifications.none': 'Not received',
  //#if (Email)
  'settings.notifications.verifyEmail': 'Verify email',
  //#endif
  'settings.notifications.mandatory': 'Always delivered: {{channels}}',
  'settings.notifications.allowBrowser': 'Allow this browser',
  'settings.notifications.blocked':
    'Blocked by the browser. Allow it in the browser’s site settings',
};
//#endif
