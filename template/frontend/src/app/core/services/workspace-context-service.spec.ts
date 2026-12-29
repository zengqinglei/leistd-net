//#if (TenantWorkspace)
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { NavigationEnd, Router, provideRouter } from '@angular/router';
import { Subject } from 'rxjs';

import { AuthService } from './auth-service';
import { AuthorizationService } from './authorization-service';
import { SessionContextService } from './session-context-service';
//#if (IncludeRealTime || IncludeNotifications)
import { SignalRService } from './signalr-service';
//#endif
import { WorkspaceContextService } from './workspace-context-service';

describe('WorkspaceContextService', () => {
  it('uses the last available workspace, then the first, then the platform landing', () => {
    const previous = localStorage.getItem('last-workspace');
    onTestFinished(() =>
      previous === null
        ? localStorage.removeItem('last-workspace')
        : localStorage.setItem('last-workspace', previous),
    );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: () => ({}) } },
      ],
    });
    const service = TestBed.inject(WorkspaceContextService);
    service.workspaces.set([
      { name: 'acme', tenantId: 'a', userId: 'member-a' },
      { name: 'globex', tenantId: 'b', userId: 'member-b' },
    ]);
    localStorage.setItem('last-workspace', 'globex');
    expect(service.landingUrl()).toBe('/w/globex/platform');
    localStorage.setItem('last-workspace', 'removed');
    expect(service.landingUrl()).toBe('/w/acme/platform');
    service.workspaces.set([]);
    service.canAccessConsole.set(true);
    expect(service.landingUrl()).toBe('/platform');
  });

  it('returns to the area used last, both inside a workspace and on the host', () => {
    const stored = new Map([['last-area', 'workspace']]);
    vi.stubGlobal('localStorage', {
      getItem: (key: string) => stored.get(key) ?? null,
      setItem: (key: string, value: string) => stored.set(key, value),
    });
    onTestFinished(() => void vi.unstubAllGlobals());
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: () => ({}) } },
      ],
    });
    const service = TestBed.inject(WorkspaceContextService);
    service.workspaces.set([{ name: 'acme', tenantId: 'a', userId: 'member-a' }]);

    stored.set('last-workspace', 'acme');
    expect(service.landingUrl()).toBe('/w/acme/workspace');
    stored.set('last-workspace', '');
    service.canAccessConsole.set(true);
    expect(service.landingUrl()).toBe('/workspace');
  });

  it.each([null, 'platform'])(
    'sends a host user without platform access to the workspace (last area: %s)',
    (area) => {
      const stored = new Map(area ? [['last-area', area]] : []);
      vi.stubGlobal('localStorage', { getItem: (key: string) => stored.get(key) ?? null });
      onTestFinished(() => void vi.unstubAllGlobals());
      TestBed.configureTestingModule({
        providers: [
          provideRouter([]),
          { provide: AuthService, useValue: { currentUser: () => ({}) } },
        ],
      });
      const service = TestBed.inject(WorkspaceContextService);

      expect(service.landingUrl()).toBe('/workspace');
      stored.set('last-workspace', '');
      expect(service.landingUrl()).toBe('/workspace');
    },
  );

  describe('switchTo', () => {
    function setup(url: string) {
      const navigateByUrl = vi.fn().mockResolvedValue(true);
      TestBed.configureTestingModule({
        providers: [{ provide: Router, useValue: { url, events: new Subject(), navigateByUrl } }],
      });
      return { service: TestBed.inject(WorkspaceContextService), navigateByUrl };
    }

    it('returns from a host-only console page to the tenant landing', () => {
      const { service, navigateByUrl } = setup('/platform/open-applications');

      service.switchTo('acme');

      expect(navigateByUrl).toHaveBeenCalledWith('/w/acme/platform');
    });

    it.each(['/platform/settings', '/workspace/dashboard'])(
      'preserves %s when switching between tenants',
      (path) => {
        const { service, navigateByUrl } = setup(`/w/acme${path}?tab=general#details`);

        service.switchTo('globex');

        expect(navigateByUrl).toHaveBeenCalledWith(`/w/globex${path}`);
      },
    );

    it('opens the platform landing when entering the console', () => {
      const { service, navigateByUrl } = setup('/w/acme/platform/settings');

      service.switchTo(null);

      expect(navigateByUrl).toHaveBeenCalledWith('/platform');
    });
  });

  it('discards a late context load after a newer workspace selection', async () => {
    const completions: (() => void)[] = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: () => ({ tenantId: null }) } },
        { provide: AuthorizationService, useValue: { clear: vi.fn(), loaded: () => false } },
        {
          provide: SessionContextService,
          useValue: { establish: () => new Promise<void>((resolve) => completions.push(resolve)) },
        },
        //#if (IncludeRealTime || IncludeNotifications)
        {
          provide: SignalRService,
          useValue: { setWorkspace: () => new Promise<void>(() => undefined) },
        },
        //#endif
      ],
    });
    const context = TestBed.inject(WorkspaceContextService);
    const first = context.establish('acme');
    await Promise.resolve();
    const second = context.establish('globex');
    await Promise.resolve();
    completions[1]();
    expect(await second).toBe(true);
    completions[0]();
    expect(await first).toBe(false);
    expect(context.requestScope()).toBe('globex');
  });
  it('shares recovery across simultaneous unavailable responses and releases it when finished', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const service = TestBed.inject(WorkspaceContextService);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const first = service.recoverUnavailable();
    const second = service.recoverUnavailable();
    expect(second).toBe(first);
    TestBed.inject(HttpTestingController).expectOne('/api/v1/auth/me/workspaces').flush([]);
    await Promise.resolve();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/v1/permissions/current')
      .flush({ permissions: [], isSuperAdmin: false, versionToken: 'home' });
    await first;
    expect(navigate).toHaveBeenCalledTimes(1);
    TestBed.inject(HttpTestingController).verify();
  });

  it('shares an empty directory for the session and requests it again for the next subject', async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: () => ({ tenantId: 'tenant-a' }) } },
      ],
    });
    const service = TestBed.inject(WorkspaceContextService);
    const http = TestBed.inject(HttpTestingController);
    const directory = '/api/v1/auth/me/workspaces';
    const first = service.refresh();
    const second = service.refresh();
    const pending = http.match(directory);
    for (const request of pending) request.flush([]);
    await Promise.all([first, second]);
    expect(pending).toHaveLength(1);

    await service.refresh();
    http.expectNone(directory);
    service.clear();
    const next = service.refresh();
    http.expectOne(directory).flush([]);
    await next;
    http.verify();
  });

  it('remembers the console as a committed landing without changing the current scope in another tab', () => {
    const events = new Subject<NavigationEnd>();
    const previous = localStorage.getItem('last-workspace');
    onTestFinished(() =>
      previous === null
        ? localStorage.removeItem('last-workspace')
        : localStorage.setItem('last-workspace', previous),
    );
    TestBed.configureTestingModule({ providers: [{ provide: Router, useValue: { events } }] });
    const service = TestBed.inject(WorkspaceContextService);
    events.next(new NavigationEnd(1, '/w/acme/platform', '/w/acme/platform'));
    expect(localStorage.getItem('last-workspace')).toBe('acme');
    events.next(new NavigationEnd(2, '/platform', '/platform'));
    expect(service.current()).toBeNull();
    expect(localStorage.getItem('last-workspace')).toBe('');
  });
});
//#endif
