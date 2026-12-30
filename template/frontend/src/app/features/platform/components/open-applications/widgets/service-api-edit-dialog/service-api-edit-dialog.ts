import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  input,
  model,
  signal,
  viewChild,
} from '@angular/core';
import { disabled, form, FormField, required, validate } from '@angular/forms/signals';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSelectImports } from '@spartan-ng/helm/select';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { HlmSwitch } from '@spartan-ng/helm/switch';
import { firstValueFrom, Observable } from 'rxjs';

import { DialogClose } from '../../../../../../core/components/dialog-close/dialog-close';
import { injectFormSubmission } from '../../../../../../core/validation/form-submission';
import { ReadonlyField } from '../../../../../../shared/components/readonly-field/readonly-field';
import { DialogFocus } from '../../../../../../shared/directives/dialog-focus';
import { ImeGuard } from '../../../../../../shared/directives/ime-guard';
import { KeepOpenOnHistory } from '../../../../../../shared/directives/keep-open-on-history';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import {
  CreateServiceApiInputDto,
  ServiceApiOutputDto,
  ServiceClientOutputDto,
  UpdateServiceApiInputDto,
} from '../../../../dtos/open-application.dto';

interface ServiceApiFormModel {
  name: string;
  audience: string;
  displayName: string;
  ownerClientId: string;
  exchangeTarget: boolean;
  external: boolean;
  disabled: boolean;
}

type SwitchField = 'exchangeTarget' | 'external' | 'disabled';

/**
 * 服务 API 的新建与编辑：名称与受众只在新建时填写；所属客户端从内部服务里选；停用只在编辑时出现。
 * 格式与唯一性由服务端判定，这里只校验必填与名称不含斜杠。
 */
@Component({
  selector: 'app-service-api-edit-dialog',
  imports: [
    DialogFocus,
    ImeGuard,
    KeepOpenOnHistory,
    DialogClose,
    FormField,
    ReadonlyField,
    HlmButton,
    HlmInput,
    HlmSpinner,
    HlmSwitch,
    ...HlmDialogImports,
    ...HlmFieldImports,
    ...HlmSelectImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  templateUrl: './service-api-edit-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ServiceApiEditDialog {
  private readonly formRoot = viewChild.required<ElementRef<HTMLElement>>('formRoot');
  private readonly submitForm = injectFormSubmission();
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  readonly visible = model(false);
  /** 编辑的 API；为空时新建。 */
  readonly api = input<ServiceApiOutputDto | null>(null);
  readonly clients = input<ServiceClientOutputDto[]>([]);
  readonly saveAction =
    input.required<
      (dto: CreateServiceApiInputDto | UpdateServiceApiInputDto) => Observable<unknown>
    >();

  readonly isEditMode = computed(() => this.api() !== null);
  readonly saving = computed(() => this.apiForm().submitting());

  protected readonly formModel = signal<ServiceApiFormModel>(this.emptyModel());

  readonly apiForm = form(this.formModel, (path) => {
    required(path.name, { when: () => !this.isEditMode() });
    required(path.audience, { when: () => !this.isEditMode() });
    disabled(path.name, { when: () => this.isEditMode() });
    disabled(path.audience, { when: () => this.isEditMode() });
    required(path.ownerClientId);
    // 名称是更新接口的路由段，不能含斜杠；其余格式由服务端判定
    validate(path.name, (ctx) =>
      !this.isEditMode() && ctx.value().includes('/') ? { kind: 'slashNotAllowed' } : null,
    );
  });

  /** 所属客户端只能是内部服务；存量数据的所属客户端不在其中时仍列出，免得编辑时被悄悄换掉。 */
  readonly ownerOptions = computed(() => {
    const owners = this.clients()
      .filter((client) => client.kind === 'internal')
      .map((client) => client.clientId);
    const current = this.api()?.ownerClientId;
    return current && !owners.includes(current) ? [current, ...owners] : owners;
  });

  constructor() {
    effect(() => {
      const api = this.api();
      if (!this.visible()) return;
      this.apiForm().reset();
      this.formModel.set(
        api
          ? {
              name: api.name,
              audience: api.audience,
              displayName: api.displayName ?? '',
              ownerClientId: api.ownerClientId,
              exchangeTarget: api.exchangeTarget,
              external: api.external,
              disabled: api.disabled,
            }
          : this.emptyModel(),
      );
    });
  }

  // hlm-switch 为 CVA（checked 非 ModelSignal），Signal Forms 的 [formField] 不适配；直接回写模型。
  setSwitch(field: SwitchField, checked: boolean): void {
    this.apiForm().markAsDirty();
    this.formModel.update((model) => ({ ...model, [field]: checked }));
  }

  onDialogStateChange(state: BrnDialogState): void {
    this.visible.set(state === 'open');
  }

  async save(): Promise<void> {
    this.formModel.update((value) => ({
      ...value,
      name: value.name.trim(),
      audience: value.audience.trim(),
    }));
    await this.submitForm(this.apiForm, this.formRoot().nativeElement, async () => {
      const model = this.formModel();
      const common = {
        displayName: model.displayName.trim() || null,
        ownerClientId: model.ownerClientId,
        exchangeTarget: model.exchangeTarget,
        external: model.external,
      };
      const dto: CreateServiceApiInputDto | UpdateServiceApiInputDto = this.isEditMode()
        ? { ...common, disabled: model.disabled }
        : { ...common, name: model.name, audience: model.audience };
      await firstValueFrom(this.saveAction()(dto), { defaultValue: undefined });
    });
  }

  private emptyModel(): ServiceApiFormModel {
    return {
      name: '',
      audience: '',
      displayName: '',
      ownerClientId: '',
      exchangeTarget: false,
      external: false,
      disabled: false,
    };
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'app.startup.loading': 'Loading...',
  'common.cancel': 'Cancel',
  'common.save': 'Save',
  'openApp.serviceApi.dialog.createHeader': 'New service API',
  'openApp.serviceApi.dialog.editHeader': 'Edit service API',
  'openApp.serviceApi.dialog.description':
    'The name is the OAuth scope and the audience is written to the token. Neither can change after creation.',
  'openApp.serviceApi.field.name': 'Name (scope)',
  'openApp.serviceApi.field.namePlaceholder': 'e.g. orders.read',
  'openApp.serviceApi.field.audience': 'Audience',
  'openApp.serviceApi.field.audiencePlaceholder': 'e.g. https://orders.internal',
  'openApp.serviceApi.field.displayName': 'Display name',
  'openApp.serviceApi.field.owner': 'Owner client',
  'openApp.serviceApi.field.ownerPlaceholder': 'Select an internal service',
  'openApp.serviceApi.field.ownerHint':
    'Only the owner client may exchange user tokens issued for this API.',
  'openApp.serviceApi.field.exchangeTarget': 'Can be an exchange target',
  'openApp.serviceApi.field.external': 'Open to external partners',
  'openApp.serviceApi.field.disabled': 'Disabled',
  'openApp.serviceApi.field.disabledHint':
    'No new tokens are issued for this API. Existing grants are kept.',
  'openApp.serviceApi.noOwners': 'Create an internal service client first',
};
//#endif
