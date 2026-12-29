//#if (RemoteTokenAuth)
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

import { HomeRouteService } from '../routing/home-route-service';

/** `/home` 只作中转：从本站发起、没有原目标的登录回到这里，再转去默认去向。 */
export const homeGuard: CanActivateFn = async () => {
  const router = inject(Router);
  return router.parseUrl(await inject(HomeRouteService).url());
};
//#endif
