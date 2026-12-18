import { DestroyRef, DOCUMENT, effect, inject, Injectable, signal } from '@angular/core';
import { ActivatedRoute, ActivatedRouteSnapshot, CanDeactivateFn } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif

import { ConfirmService } from '../feedback/confirm-service';

@Injectable({ providedIn: 'root' })
export class UnsavedChangesService {
  private readonly drafts = signal(new Map<ActivatedRoute, () => boolean>());

  constructor() {
    const window = inject(DOCUMENT).defaultView!;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    effect((cleanup) => {
      if ([...this.drafts().values()].some((dirty) => dirty())) {
        window.addEventListener('beforeunload', warn);
        cleanup(() => window.removeEventListener('beforeunload', warn));
      }
    });
  }

  /** 在面板的注入上下文中登记。复用路由时 snapshot 会变，离开时才读取。 */
  register(dirty: () => boolean): void {
    const route = inject(ActivatedRoute);
    this.drafts.update((drafts) => new Map(drafts).set(route, dirty));
    inject(DestroyRef).onDestroy(() => {
      const remaining = new Map(this.drafts());
      remaining.delete(route);
      this.drafts.set(remaining);
    });
  }

  hasChanges(snapshot: ActivatedRouteSnapshot): boolean {
    return [...this.drafts()].some(([route, dirty]) => route.snapshot === snapshot && dirty());
  }
}

export const unsavedChangesGuard: CanDeactivateFn<unknown> = (_, route) => {
  if (!inject(UnsavedChangesService).hasChanges(route)) return true;
  //#if (IncludeLocalization)
  const transloco = inject(TranslocoService);
  //#endif
  return inject(ConfirmService).open({
    variant: 'destructive',
    //#if (IncludeLocalization)
    header: transloco.translate('common.unsavedChangesTitle'),
    message: transloco.translate('common.unsavedChanges'),
    confirmText: transloco.translate('common.discardChanges'),
    cancelText: transloco.translate('common.continueEditing'),
    //#else
    header: 'Unsaved changes',
    message: 'Discard your unsaved changes?',
    confirmText: 'Discard changes',
    cancelText: 'Continue editing',
    //#endif
  });
};
