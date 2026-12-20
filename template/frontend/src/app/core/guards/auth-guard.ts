import { inject } from '@angular/core';
//#if (LocalIdentity)
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { Observable, of } from 'rxjs';
//#else
import { CanActivateFn, UrlTree } from '@angular/router';
import { NEVER, Observable, of } from 'rxjs';
//#endif
import { switchMap } from 'rxjs/operators';

//#if (LocalIdentity)
import { ReturnUrlService } from '../routing/return-url-service';
//#endif
import { AuthService } from '../services/auth-service';
import { StartupService } from '../services/startup-service';

/** 要求已认证；启动失败时先由 {@link StartupService.settled} 拦下，不当作未登录。 */
export const authGuard: CanActivateFn = (_route, state) => {
  const authService = inject(AuthService);
  //#if (LocalIdentity)
  const router = inject(Router);
  const returnUrls = inject(ReturnUrlService);
  //#endif

  return inject(StartupService)
    .settled(state.url)
    .pipe(
      switchMap((started): Observable<boolean | UrlTree> => {
        if (!started) {
          return of(false);
        }

        if (authService.isAuthenticated()) {
          //#if (LocalIdentity)
          // 受限会话（组织要求两步验证而本人尚未启用）只能去设置页，完成后回到这次要去的地方；
          // 服务端同样只放行设置所需的接口
          if (authService.currentUser()?.twoFactorSetupRequired) {
            return of(returnUrls.twoFactorSetup(state.url));
          }
          //#endif
          return of(true);
        }

        //#if (RemoteTokenAuth)
        // 整页去签发方：不结束导航，否则首次导航结束即撤遮罩，跳走前先露一页空白。
        authService.startLogin(state.url);
        return NEVER;
        //#else
        return of(
          router.createUrlTree(['/auth/login'], {
            queryParams: { returnUrl: state.url },
          }),
        );
        //#endif
      }),
    );
};
