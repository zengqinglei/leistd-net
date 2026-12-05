import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { toast } from '@spartan-ng/brain/sonner';
import { of, throwError } from 'rxjs';

import {
  confirmWithPassword,
  reauthenticateClosed,
  reauthenticateForm,
} from '../../../../../../core/components/reauthenticate-dialog/reauthenticate-dialog.testing';
import { ApplicationHttpError } from '../../../../../../core/errors/application-http-error';
import { ConfirmService } from '../../../../../../core/feedback/confirm-service';
//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { AccountPreferencesService } from '../../../../../../core/services/account-preferences-service';
import { AuthService } from '../../../../../../core/services/auth-service';
import { ServiceClientOutputDto } from '../../../../dtos/open-application.dto';
import { OpenApplicationService } from '../../../../services/open-application-service';
import { ServiceClientsPanel } from './service-clients-panel';

import type { MockedObject } from 'vitest';

function rejection(code: string, status = 400, detail = code): ApplicationHttpError {
  return ApplicationHttpError.from(new HttpErrorResponse({ status, error: { code, detail } }));
}

function client(overrides: Partial<ServiceClientOutputDto> = {}): ServiceClientOutputDto {
  return {
    id: 'orders-sync',
    clientId: 'orders-sync',
    displayName: 'Orders sync',
    kind: 'internal',
    scopes: ['orders.read'],
    clientCredentials: true,
    tokenExchange: false,
    exchangeTargets: [],
    partnerName: null,
    partnerContact: null,
    partnerNote: null,
    ownedApis: [],
    creationTime: '2026-01-01T00:00:00Z',
    ...overrides,
  };
}

/** 机器客户端页签：URL 里的筛选、写操作的确认身份重试与删除被拒时的说明。 */
describe('ServiceClientsPanel', () => {
  let fixture: ComponentFixture<ServiceClientsPanel>;
  let component: ServiceClientsPanel;
  let router: Router;
  let service: Pick<
    MockedObject<OpenApplicationService>,
    | 'getServiceClients'
    | 'getServiceApis'
    | 'createServiceClient'
    | 'updateServiceClient'
    | 'resetServiceClientSecret'
    | 'deleteServiceClient'
  >;
  const rows = [
    client(),
    client({ id: 'acme', clientId: 'acme', displayName: 'ACME Logistics', kind: 'partner' }),
  ];

  beforeEach(async () => {
    service = {
      getServiceClients: vi.fn().mockReturnValue(of(rows)),
      getServiceApis: vi.fn().mockReturnValue(of([])),
      createServiceClient: vi.fn(),
      updateServiceClient: vi.fn(),
      resetServiceClientSecret: vi.fn(),
      deleteServiceClient: vi.fn(),
    };
    await TestBed.configureTestingModule({
      imports: [ServiceClientsPanel],
      providers: [
        provideRouter([{ path: 'platform/open-applications', children: [] }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({ id: 'admin', hasPassword: true }),
            loadUser: () => of(undefined),
            signInAgain: vi.fn(),
          },
        },
        { provide: ConfirmService, useValue: { open: () => Promise.resolve(true) } },
        { provide: OpenApplicationService, useValue: service },
      ],
    }).compileComponents();
    router = TestBed.inject(Router);
    await router.navigate(['/platform/open-applications'], { queryParams: { tab: 'clients' } });
    TestBed.inject(AccountPreferencesService);
    fixture = TestBed.createComponent(ServiceClientsPanel);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  afterEach(() => fixture.destroy());

  it('filters by kind and keyword from the URL', async () => {
    expect(component.rows()).toHaveLength(2);

    await router.navigate([], { queryParams: { tab: 'clients', kind: 'partner' } });
    await fixture.whenStable();
    expect(component.rows().map((row) => row.id)).toEqual(['acme']);

    await router.navigate([], { queryParams: { tab: 'clients', keyword: 'orders' } });
    await fixture.whenStable();
    expect(component.rows().map((row) => row.id)).toEqual(['orders-sync']);
  });

  it('confirms the administrator and retries the save with the password', async () => {
    service.updateServiceClient
      .mockReturnValueOnce(throwError(() => rejection('Auth:ReauthenticationRequired')))
      .mockReturnValueOnce(of(client()));
    component.openEditDialog(rows[0]);
    const data = {
      displayName: 'Orders sync',
      scopes: ['orders.read'],
      clientCredentials: true,
      tokenExchange: false,
      exchangeTargets: [],
    };

    component.handleSave(data).subscribe();
    await fixture.whenStable();
    expect(service.updateServiceClient).toHaveBeenCalledWith('orders-sync', {
      ...data,
      currentPassword: undefined,
      twoFactorCode: undefined,
      passkey: undefined,
    });
    await expect.poll(() => reauthenticateForm()).not.toBeNull();

    await confirmWithPassword(fixture, 'admin-password');

    expect(service.updateServiceClient).toHaveBeenLastCalledWith('orders-sync', {
      ...data,
      currentPassword: 'admin-password',
      twoFactorCode: undefined,
      passkey: undefined,
    });
    expect(await reauthenticateClosed(fixture)).toBe(true);
    expect(component.editDialogVisible()).toBe(false);
  });

  it('shows the reset secret once after confirming the administrator', async () => {
    service.resetServiceClientSecret
      .mockReturnValueOnce(throwError(() => rejection('Auth:ReauthenticationRequired')))
      .mockReturnValueOnce(of({ clientSecret: 'new-secret' }));

    const pending = component.handleResetSecret(rows[0]);
    await expect.poll(() => reauthenticateForm()).not.toBeNull();
    await confirmWithPassword(fixture, 'admin-password');
    await pending;

    expect(service.resetServiceClientSecret).toHaveBeenLastCalledWith('orders-sync', {
      currentPassword: 'admin-password',
      twoFactorCode: undefined,
      passkey: undefined,
    });
    expect(component.secretDialogVisible()).toBe(true);
    expect(component.secretKind()).toBe('reset');
    expect(component.secretValue()).toBe('new-secret');
    expect(component.secretClient()).toEqual({
      clientId: 'orders-sync',
      displayName: 'Orders sync',
    });
  });

  // 服务端把仍归它所属的 API 名单写在错误说明里，页面照常显示说明
  it('shows the server explanation when the client still owns service APIs', async () => {
    const error = vi.spyOn(toast, 'error').mockImplementation(() => '');
    const detail = 'The client still owns service APIs: orders.read, billing.write';
    service.deleteServiceClient.mockReturnValueOnce(
      throwError(() => rejection('ServiceClient:OwnsServiceApi', 409, detail)),
    );

    await component.handleDelete(client({ ownedApis: ['orders.read', 'billing.write'] }));

    expect(service.deleteServiceClient).toHaveBeenCalledOnce();
    expect(error).toHaveBeenCalledOnce();
    expect(String(error.mock.calls[0][1]?.description)).toContain(detail);
  });
});
