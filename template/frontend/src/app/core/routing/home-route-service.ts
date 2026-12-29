import { Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';

//#if (!TenantWorkspace)
import { AuthorizationService } from '../services/authorization-service';
//#else
import { WorkspaceContextService } from '../services/workspace-context-service';
//#endif
//#if (!TenantWorkspace)
import { lastArea, rememberArea } from './last-area';
//#else
import { rememberArea } from './last-area';
//#endif

/**
 * 登录后没有原目标时去哪：回到上次停留的区；没有记录时，有任一平台入口权限的进管理后台，其余进工作空间。
 * 按权限判断，不按角色名或超管标志。由根组件创建，从启动起记录停留的区。
 */
@Injectable({ providedIn: 'root' })
export class HomeRouteService {
  //#if (!TenantWorkspace)
  private readonly authorization = inject(AuthorizationService);
  //#else
  private readonly workspace = inject(WorkspaceContextService);
  //#endif

  constructor() {
    inject(Router)
      .events.pipe(takeUntilDestroyed())
      .subscribe((event) => {
        if (event instanceof NavigationEnd) rememberArea(event.urlAfterRedirects);
      });
  }

  /** 默认去向；会话上下文（用户、权限）须已就位。 */
  async url(): Promise<string> {
    //#if (TenantWorkspace)
    await this.workspace.refresh('reload');
    return this.workspace.landingUrl();
    //#else
    return this.authorization.canAccessPlatform() && lastArea() !== 'workspace'
      ? '/platform'
      : '/workspace';
    //#endif
  }
}
