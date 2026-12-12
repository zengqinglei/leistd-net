import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  TemplateRef,
  contentChild,
  inject,
  input,
  output,
} from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideListFilter, lucideRotateCcw } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmSheetImports } from '@spartan-ng/helm/sheet';

import { ToolbarFit } from '../../directives/toolbar-fit';
//#if (!IncludeLocalization)
import { englishText } from '../../utils/english-text';
//#endif

@Component({
  selector: 'app-list-filter-reset',
  host: { class: 'contents' },
  // prettier-ignore
  imports: [
    NgTemplateOutlet,
    NgIcon,
    HlmButton,
    HlmBadge,
    ...HlmSheetImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucideListFilter, lucideRotateCcw })],
  templateUrl: './list-filter-reset.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ListFilterReset {
  readonly active = input.required<boolean>();
  readonly rangeSelected = input(false);
  readonly resetFilters = output<void>();
  protected readonly range = contentChild<TemplateRef<unknown>>('dateRange');
  protected readonly fit = inject(ToolbarFit);
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif
}
//#if (!IncludeLocalization)

const ENGLISH: Record<string, string> = {
  'common.filters': 'Filters',
  'common.resetFilters': 'Reset',
  'common.close': 'Close',
  'common.done': 'Done',
  'common.resetFiltersHint': 'Reset search and filters and return to the first page.',
};
//#endif
