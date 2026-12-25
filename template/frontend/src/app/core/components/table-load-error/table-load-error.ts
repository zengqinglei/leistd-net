import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif

import { ListEmpty } from '../../../shared/components/list-empty/list-empty';
//#if (!IncludeLocalization)
import { englishText } from '../../../shared/utils/english-text';
//#endif
import { FullPageNavigationService } from '../../routing/full-page-navigation-service';

/**
 * 表格 `@defer` 块的 `@error` 内容：代码分块加载失败，多半是发版后旧分块被替换。
 * 浏览器在同一文档里缓存失败的动态导入，原地重试拿不到新分块，只能刷新页面。
 */
@Component({
  selector: 'app-table-load-error',
  // prettier-ignore
  imports: [
    ListEmpty,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  host: { class: 'block h-(--table-placeholder-height)' },
  templateUrl: './table-load-error.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TableLoadError {
  protected readonly fullPage = inject(FullPageNavigationService);
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.loadFailed': "Couldn't load the list",
  'common.contentOutdated':
    'The app may have been updated, or the network is down. Refresh the page and try again.',
  'common.refreshPage': 'Refresh page',
};
//#endif
