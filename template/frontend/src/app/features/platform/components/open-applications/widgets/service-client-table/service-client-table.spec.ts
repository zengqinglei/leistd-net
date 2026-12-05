import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, DeferBlockState, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif
import { page, userEvent } from 'vitest/browser';

//#if (IncludeLocalization)
import globalEn from '../../../../../../../../public/i18n/en.json';
import openAppEn from '../../../../../../../../public/i18n/openApp/en.json';
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { readRowMenu } from '../../../../../../shared/utils/row-menu.testing';
import { ServiceClientOutputDto } from '../../../../dtos/open-application.dto';
import { ServiceClientTable } from './service-client-table';

/** 机器客户端表格的操作列：编辑与重置密钥平铺，删除在分隔线之后；窄屏全部收进菜单。 */
describe('ServiceClientTable', () => {
  let fixture: ComponentFixture<ServiceClientTable>;

  function client(overrides: Partial<ServiceClientOutputDto> = {}): ServiceClientOutputDto {
    return {
      id: 'orders-sync',
      clientId: 'orders-sync',
      displayName: 'Orders sync',
      kind: 'internal',
      scopes: ['orders.read', 'billing.read'],
      clientCredentials: true,
      tokenExchange: true,
      exchangeTargets: ['orders.read'],
      partnerName: null,
      partnerContact: null,
      partnerNote: null,
      ownedApis: [],
      creationTime: '2026-01-01T00:00:00Z',
      ...overrides,
    };
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ServiceClientTable],
      // prettier-ignore
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    }).compileComponents();
    //#if (IncludeLocalization)
    const transloco = TestBed.inject(TranslocoService);
    transloco.setTranslation(globalEn, 'en');
    transloco.setTranslation(openAppEn, 'openApp/en');
    //#endif
    fixture = TestBed.createComponent(ServiceClientTable);
  });

  async function render(clients: ServiceClientOutputDto[]): Promise<HTMLElement> {
    fixture.componentRef.setInput('clients', clients);
    for (const block of await fixture.getDeferBlocks()) {
      await block.render(DeferBlockState.Complete);
    }
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  // 重置密钥使旧密钥立即失效、删除不可恢复：都在「…」分隔线之后，只有编辑平铺
  it('lays edit flat and keeps secret reset and deletion in the menu after a separator', async () => {
    await page.viewport(1280, 800);
    onTestFinished(() => page.viewport(1280, 800));
    const host = await render([client()]);
    const trigger = () => host.querySelector<HTMLElement>('tbody button[aria-haspopup="menu"]')!;
    const settle = () => fixture.whenStable();

    const flat = Array.from(
      host.querySelectorAll<HTMLElement>('tbody button:not([aria-haspopup]) ng-icon'),
    )
      .filter((icon) => icon.checkVisibility())
      .map((icon) => icon.getAttribute('name'));
    expect(flat).toEqual(['lucidePencil']);
    expect(await readRowMenu(trigger(), settle)).toEqual(['!lucideRefreshCw', '!lucideTrash2']);

    await page.viewport(390, 844);
    expect(await readRowMenu(trigger(), settle)).toEqual([
      'lucidePencil',
      '|',
      '!lucideRefreshCw',
      '!lucideTrash2',
    ]);
  });

  it('emits the row for each action', async () => {
    await page.viewport(1280, 800);
    const row = client();
    const host = await render([row]);
    const edited: ServiceClientOutputDto[] = [];
    const reset: ServiceClientOutputDto[] = [];
    fixture.componentInstance.edit.subscribe((value) => edited.push(value));
    fixture.componentInstance.resetSecret.subscribe((value) => reset.push(value));

    host
      .querySelector<HTMLButtonElement>('tbody button:has(ng-icon[name="lucidePencil"])')!
      .click();
    const trigger = host.querySelector<HTMLElement>('tbody button[aria-haspopup="menu"]')!;
    await userEvent.click(trigger);
    await expect.poll(() => trigger.getAttribute('aria-expanded')).toBe('true');
    await userEvent.click(
      document.querySelector<HTMLElement>(
        'hlm-dropdown-menu [hlmDropdownMenuItem]:has(ng-icon[name="lucideRefreshCw"])',
      )!,
    );

    expect(edited).toEqual([row]);
    expect(reset).toEqual([row]);
  });

  it('summarizes the callable APIs, the kind and the exchange state', async () => {
    await page.viewport(1800, 900);
    onTestFinished(() => page.viewport(1280, 800));
    const host = await render([
      client(),
      client({
        id: 'acme',
        clientId: 'acme',
        kind: 'partner',
        scopes: [],
        tokenExchange: false,
        exchangeTargets: [],
      }),
    ]);

    const [internalRow, partnerRow] = Array.from(host.querySelectorAll('tbody tr'));
    expect(
      internalRow.querySelector('[data-testid="service-client-scopes-summary"]')?.textContent,
    ).toMatch(/orders\.read\s*\+1/);
    expect(internalRow.textContent).toContain('Internal service');
    expect(internalRow.textContent).toContain('On (1)');
    expect(partnerRow.textContent).toContain('External partner');
    expect(partnerRow.textContent).toContain('Off');
    expect(partnerRow.querySelector('[data-testid="service-client-scopes-summary"]')).toBeNull();
  });
});
