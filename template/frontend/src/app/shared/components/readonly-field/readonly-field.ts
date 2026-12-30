import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/**
 * 表单里不可改的字段（如创建后固定的标识）：标签加文字，与同行输入框等高对齐。
 * 不用禁用的输入框：那会让人以为换个条件就能改，长值还会被裁掉。
 */
@Component({
  selector: 'app-readonly-field',
  template: `
    <dl class="flex flex-col gap-3 text-sm">
      <dt class="leading-snug font-medium">{{ label() }}</dt>
      <dd class="flex min-h-9 items-center" [class.font-mono]="mono()">
        <span class="min-w-0 wrap-anywhere">{{ value() }}</span>
      </dd>
    </dl>
  `,
  host: { class: 'block' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReadonlyField {
  readonly label = input.required<string>();
  readonly value = input.required<string>();
  /** 机器标识用等宽字体。 */
  readonly mono = input(false);
}
