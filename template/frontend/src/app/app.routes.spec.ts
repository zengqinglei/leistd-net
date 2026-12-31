import { Location } from '@angular/common';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Route, Router, Routes } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
//#if (RemoteTokenAuth)
import { of } from 'rxjs';
//#endif

import { routes } from './app.routes';
import { authGuard } from './core/guards/auth-guard';
import { forbiddenGuard } from './core/guards/permission-guard';
//#if (IncludeLocalization)
import { provideTranslocoTesting } from './core/i18n/transloco.testing';
//#endif
//#if (RemoteTokenAuth)
import { HomeRouteService } from './core/routing/home-route-service';
//#endif
import { provideAppRouter } from './core/routing/router-config';
//#if (RemoteTokenAuth)
import { AuthService } from './core/services/auth-service';
import { PROTECTED_ROUTE_PREFIXES, StartupService } from './core/services/startup-service';
//#else
import { PROTECTED_ROUTE_PREFIXES } from './core/services/startup-service';
//#endif
import { NotFound } from './features/public/components/not-found/not-found';
import { PLATFORM_ENTRY_PERMISSIONS } from './shared/constants/permission.constants';

@Component({ selector: 'app-public-root-stub', template: 'Public home' })
class PublicRoot {}

describe('top-level routes', () => {
  const concreteRoutes: Routes = routes.flatMap((route) =>
    route.children?.length === 1 && route.children[0].path === ''
      ? route.children.map((child) => ({
          ...child,
          path: route.path,
          canActivate: [...(route.canActivate ?? []), ...(child.canActivate ?? [])],
        }))
      : [route],
  );
  const isCatchAllPrefix = (r: Route) => r.path === '' && !!r.loadChildren;
  const isWildcard = (r: Route) => r.path === '**';

  it('reaches the public root without running protected-route guards', async () => {
    const protectedGuard = vi.fn(() => false);
    TestBed.configureTestingModule({
      providers: [
        provideAppRouter(
          routes.map((route) =>
            isCatchAllPrefix(route)
              ? { ...route, loadChildren: () => [{ path: '', component: PublicRoot }] }
              : route.canActivate
                ? { ...route, canActivate: [protectedGuard] }
                : route,
          ),
        ),
      ],
    });
    const harness = await RouterTestingHarness.create();

    await harness.navigateByUrl('/', PublicRoot);

    expect(protectedGuard).not.toHaveBeenCalled();
    expect(harness.routeNativeElement?.textContent).toBe('Public home');
    expect(TestBed.inject(Router).url).toBe('/');
  });
  //#if (RemoteTokenAuth)

  it.each([
    { signedIn: true, chosen: 1, url: '/platform' },
    { signedIn: false, chosen: 0, url: '/' },
  ])(
    'forwards /home to the default page only once signed in ($signedIn)',
    async ({ signedIn, chosen, url }) => {
      const home = routes.find((route) => route.path === 'home')!;
      expect(home.canActivate).toEqual([authGuard]);
      const defaultPage = vi.fn(async () => '/platform');
      TestBed.configureTestingModule({
        providers: [
          provideAppRouter([
            { ...home, canActivate: [() => signedIn] },
            { path: 'platform', component: PublicRoot },
          ]),
          { provide: HomeRouteService, useValue: { url: defaultPage } },
        ],
      });

      await TestBed.inject(Router).navigateByUrl('/home');

      expect(defaultPage).toHaveBeenCalledTimes(chosen);
      expect(TestBed.inject(Router).url).toBe(url);
    },
  );

  // 登录页在签发方，这个地址不再有自己的页面：直接发起登录，不多点一次
  it('starts login right away at /auth/login', async () => {
    const startLogin = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideAppRouter(routes),
        { provide: AuthService, useValue: { isAuthenticated: () => false, startLogin } },
        { provide: StartupService, useValue: { settled: () => of(true) } },
      ],
    });

    // 守卫不结束导航（整页离开），所以不等它
    void TestBed.inject(Router).navigateByUrl('/auth/login');

    await expect.poll(() => startLogin.mock.calls).toEqual([['/home']]);
  });
  //#endif

  // 扫到的路由数为零的话，下面两条都是空的。
  it('finds a non-zero number of routes', () => {
    expect(routes.length).toBeGreaterThan(3);
  });

  it('places the empty-path + loadChildren public area after all concrete paths', () => {
    const catchAllIndexes = concreteRoutes
      .map((r, i) => (isCatchAllPrefix(r) ? i : -1))
      .filter((i) => i >= 0);
    expect(
      catchAllIndexes.length,
      'No public area with an empty path and loadChildren was found; this assertion would be vacuous',
    ).toBe(1);

    const catchAllAt = catchAllIndexes[0];
    const concreteAfter = concreteRoutes
      .slice(catchAllAt + 1)
      .filter((r) => !isWildcard(r) && r.path !== '')
      .map((r) => r.path);

    expect(
      concreteAfter,
      `These concrete paths come after the empty-path public area and would be swallowed by it: ${concreteAfter.join(', ')}`,
    ).toEqual([]);
  });

  // 刷新与前进/后退还原出的 403 页靠它送回目标重新判定；两条相邻的 403 历史只差查询参数，
  // 要按查询参数变化重新执行守卫（行为见 permission-guard.spec，那里的路由声明与此一致）
  it('re-runs forbiddenGuard on the forbidden page whenever its target changes', () => {
    const forbidden = concreteRoutes.find((r) => r.path === 'forbidden');

    expect(forbidden?.canActivate).toContain(forbiddenGuard);
    expect(forbidden?.runGuardsAndResolvers).toBe('paramsOrQueryParamsChange');
  });

  it('maps PROTECTED_ROUTE_PREFIXES one-to-one to top-level authGuard routes', () => {
    const authGuarded = concreteRoutes
      .filter((r) => r.canActivate?.includes(authGuard))
      .map((r) => `/${r.path?.replace(/:[^/]+/g, '')}`)
      .sort();

    expect(
      authGuarded.length,
      'No top-level route uses authGuard; this assertion would be vacuous',
    ).toBeGreaterThan(0);

    expect(
      [...PROTECTED_ROUTE_PREFIXES].sort() as string[],
      `Routes using authGuard in the route table: ${authGuarded.join(', ')}`,
    ).toEqual(authGuarded);
  });

  it('ends with a wildcard that renders the not-found page in place instead of redirecting', () => {
    const wildcards = concreteRoutes.filter(isWildcard);

    expect(wildcards).toHaveLength(1);
    expect(routes.at(-1)).toBe(wildcards[0]);
    expect(
      wildcards[0].redirectTo,
      'Unknown URLs must not silently redirect to the home page',
    ).toBeUndefined();
    expect(wildcards[0].loadComponent).toBeDefined();
  });

  // 真实路由表：未知地址越过空路径公开区落到通配路由，地址栏保留原地址
  it('shows the not-found page for an unknown url without changing the address', async () => {
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        provideAppRouter(routes),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    const harness = await RouterTestingHarness.create();

    // 第二个参数断言落地组件的类型，不是它就抛错
    await harness.navigateByUrl('/no-such-page?from=mail', NotFound);

    expect(TestBed.inject(Router).url).toBe('/no-such-page?from=mail');
    expect(TestBed.inject(Location).path()).toBe('/no-such-page?from=mail');
  });
  //#if (RemoteTokenAuth)

  it('keeps unknown urls below /auth/login on the not-found page', async () => {
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        provideAppRouter(routes),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    const harness = await RouterTestingHarness.create();

    await harness.navigateByUrl('/auth/login/extra', NotFound);

    expect(TestBed.inject(Router).url).toBe('/auth/login/extra');
  });
  //#endif

  /** 路由守卫与菜单、重定向必须用同一份权限清单；断言同源，防止有人在路由里手写补项。 */
  it('shares the /platform route allowlist with canAccessPlatform', () => {
    const platformRoute = concreteRoutes.find((route) => route.path === 'platform');

    expect(platformRoute, 'The /platform route does not exist').toBeDefined();
    expect(platformRoute?.data?.['permissions']).toEqual([...PLATFORM_ENTRY_PERMISSIONS]);
  });
});
