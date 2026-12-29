import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif
//#if (IncludeRealTime)
import { NEVER } from 'rxjs';
//#endif

//#if (IncludeLocalization)
import en from '../../public/i18n/en.json';
import { provideTranslocoTesting } from './core/i18n/transloco.testing';
//#endif
import { provideAppRouter } from './core/routing/router-config';
import { AuthService } from './core/services/auth-service';
import { AuthorizationService } from './core/services/authorization-service';
import { LayoutService } from './core/services/layout-service';
//#if (IncludeRealTime)
import { SignalRService } from './core/services/signalr-service';
//#endif
import { PLATFORM_ROUTES } from './features/platform/platform.routes';
import { NavigationService } from './layout/services/navigation-service';

/** 页面标题由各页面自己设：遍历路由表与菜单核对，新增的双侧页面漏写平台侧标题时在这里失败。 */
describe('Titles of pages shared by the platform and tenants', () => {
  it.each([
    { side: 'platform', tenantId: null },
    { side: 'tenant', tenantId: 'acme-id' },
  ])('follow the menu names on the $side side', async ({ tenantId }) => {
    const pages = new Map<string, Type<unknown>>();
    for (const route of PLATFORM_ROUTES) {
      const page = (await route.loadComponent!()) as Type<unknown>;
      TestBed.overrideComponent(page, { set: { template: '', imports: [] } });
      pages.set(`/platform/${route.path}`.replace(/\/$/, ''), page);
    }
    TestBed.configureTestingModule({
      providers: [
        provideAppRouter([{ path: 'platform', children: [] }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { currentUser: () => ({ tenantId }) } },
        {
          provide: AuthorizationService,
          useValue: { has: () => false, hasAny: () => true, canAccessPlatform: () => true },
        },
        //#if (IncludeRealTime)
        {
          provide: SignalRService,
          useValue: {
            registerResourceEvent: () => undefined,
            watchResource: () => undefined,
            connect: () => Promise.resolve(),
            resourceSubscribed$: NEVER,
            sessionRejected$: NEVER,
            isConnected: () => false,
            lastResourceEvent: () => null,
          },
        },
        //#endif
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(),
        //#endif
      ],
    });
    //#if (IncludeLocalization)
    TestBed.inject(TranslocoService).setTranslation(en, 'en');
    //#endif
    await TestBed.inject(Router).navigateByUrl('/platform');

    const layout = TestBed.inject(LayoutService);
    const items = TestBed.inject(NavigationService)
      .menuGroups()
      .flatMap((group) => group.items)
      .filter((item) => item.side === 'both');
    expect(items.length).toBeGreaterThan(2);
    for (const item of items) {
      layout.title.set('');
      const fixture = TestBed.createComponent(pages.get(item.route)!);
      // 标题在 effect 里同步设置；不等稳定：页面的列表请求没有应答
      fixture.detectChanges();
      if (tenantId) expect(layout.title(), item.route).toMatch(/^(?!Platform )./);
      else expect(layout.title(), item.route).toBe(item.label);
      fixture.destroy();
    }
  });
});
