import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';

//#if (!TenantWorkspace)
import { PERMISSIONS } from '../../shared/constants/permission.constants';
import { AuthorizationService } from '../services/authorization-service';
//#else
import { WorkspaceContextService } from '../services/workspace-context-service';
//#endif
import { HomeRouteService } from './home-route-service';
import { lastArea } from './last-area';

@Component({ template: '' })
class Page {}

describe('HomeRouteService', () => {
  /** 用例各有一份存储：同源的其他用例文件并行时也读写 localStorage。 */
  let stored: Map<string, string>;
  let router: Router;
  let home: HomeRouteService;

  beforeEach(() => {
    stored = new Map();
    vi.stubGlobal('localStorage', {
      getItem: (key: string) => stored.get(key) ?? null,
      setItem: (key: string, value: string) => stored.set(key, value),
      removeItem: (key: string) => stored.delete(key),
    });
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        provideRouter([{ path: '**', component: Page }]),
        //#if (TenantWorkspace)
        {
          provide: WorkspaceContextService,
          useValue: { refresh: vi.fn(async () => undefined), landingUrl: () => '/w/acme/platform' },
        },
        //#endif
      ],
    });
    router = TestBed.inject(Router);
    home = TestBed.inject(HomeRouteService);
  });

  afterEach(() => void vi.unstubAllGlobals());

  it('remembers the area of every page visited and ignores shared or outside pages', async () => {
    expect(lastArea()).toBeNull();

    await router.navigateByUrl('/workspace/dashboard?tab=1');
    expect(lastArea()).toBe('workspace');
    await router.navigateByUrl('/platform/users');
    expect(lastArea()).toBe('platform');
    await router.navigateByUrl('/w/acme/workspace');
    expect(lastArea()).toBe('workspace');

    await router.navigateByUrl('/platform');
    for (const other of ['/', '/auth/login', '/workspaces', '/workspace/settings/security']) {
      await router.navigateByUrl(other);
      expect(lastArea(), other).toBe('platform');
    }
  });
  //#if (!TenantWorkspace)

  function grant(permissions: string[]): void {
    TestBed.inject(AuthorizationService).setPermissions({
      permissions,
      isSuperAdmin: false,
      versionToken: 'v1',
    });
  }

  it('chooses by permission when no area has been used yet', async () => {
    grant([]);
    expect(await home.url()).toBe('/workspace');

    grant([PERMISSIONS.users.default]);
    expect(await home.url()).toBe('/platform');
  });

  it('returns an administrator to the area used last', async () => {
    grant([PERMISSIONS.users.default]);

    await router.navigateByUrl('/workspace/dashboard');
    expect(await home.url()).toBe('/workspace');
    await router.navigateByUrl('/platform/users');
    expect(await home.url()).toBe('/platform');
  });

  it('does not return someone without platform access to the platform', async () => {
    await router.navigateByUrl('/platform');
    grant([]);

    expect(await home.url()).toBe('/workspace');
  });
  //#else

  it('reads the workspace directory again before choosing the landing page', async () => {
    expect(await home.url()).toBe('/w/acme/platform');
    expect(TestBed.inject(WorkspaceContextService).refresh).toHaveBeenCalledExactlyOnceWith(
      'reload',
    );
  });
  //#endif
});
