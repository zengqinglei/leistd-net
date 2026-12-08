import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  input,
  model,
  output,
  signal,
  viewChild,
} from '@angular/core';
import {
  FormField,
  FormValueControl,
  ValidationError,
  form,
  validate,
} from '@angular/forms/signals';
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideX } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';

import { injectFormSubmission } from '../../../../../../core/validation/form-submission';
import { ImeGuard } from '../../../../../../shared/directives/ime-guard';
import { normalizeTenantDomain } from '../../../../dtos/tenant.dto';

/**
 * 租户的一组域名（站点域名或登录邮箱域名）：输入框 +「添加」，下方徽章列出已添加项、可移除。
 * 回车与「添加」都按 {@link normalizeTenantDomain} 规范化后去重追加，格式不合规就地提示。
 *
 * 作为 Signal Forms 控件接入（`[formField]`）：整组是一个字段，服务端对这一组的错误（如站点域名已被占用）
 * 经 `errors` 显示在输入框下方。文案由父级传入。
 */
@Component({
  selector: 'app-tenant-domain-list',
  imports: [ImeGuard, FormField, NgIcon, HlmBadge, HlmButton, HlmInput, ...HlmFieldImports],
  providers: [provideIcons({ lucideX })],
  templateUrl: './tenant-domain-list.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TenantDomainList implements FormValueControl<string[]> {
  private readonly editor = viewChild.required<ElementRef<HTMLElement>>('editor');
  readonly value = model<string[]>([]);
  readonly errors = input<readonly ValidationError.WithOptionalFieldTree[]>([]);
  readonly touch = output<void>();

  readonly inputId = input.required<string>();
  readonly label = input('');
  readonly hint = input('');
  readonly placeholder = input('');
  readonly addLabel = input('');
  readonly removeLabel = input('');
  readonly invalidText = input('');

  private readonly submitForm = injectFormSubmission();
  private readonly draft = signal({ domain: '' });
  protected readonly draftForm = form(this.draft, (path) => {
    validate(path.domain, ({ value }) =>
      value().trim() && !normalizeTenantDomain(value()) ? { kind: 'tenantDomainPattern' } : null,
    );
  });

  protected async onAdd(event?: Event): Promise<void> {
    if (event instanceof KeyboardEvent) {
      // 回车只添加这一项，不提交外层表单
      event.preventDefault();
      event.stopPropagation();
    }
    if (!this.draft().domain.trim()) {
      return;
    }
    await this.submitForm(this.draftForm, this.editor().nativeElement, async () => {
      const domain = normalizeTenantDomain(this.draft().domain)!;
      if (!this.value().includes(domain)) {
        this.value.set([...this.value(), domain]);
      }
      this.draftForm().reset({ domain: '' });
    });
  }

  protected onRemove(domain: string): void {
    this.value.set(this.value().filter((item) => item !== domain));
    this.touch.emit();
  }
}
