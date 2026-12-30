import { ComponentFixture, DeferBlockState, TestBed } from '@angular/core/testing';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif
import { page } from 'vitest/browser';

//#if (IncludeLocalization)
import globalEn from '../../../../../../../../public/i18n/en.json';
import openAppEn from '../../../../../../../../public/i18n/openApp/en.json';
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { readRowMenu } from '../../../../../../shared/utils/row-menu.testing';
import { ServiceApiOutputDto } from '../../../../dtos/open-application.dto';
import { ServiceApiTable } from './service-api-table';

/** 服务 API 表格：只有编辑（桌面平铺、窄屏收进菜单），内置 API 只读、没有操作。 */
describe('ServiceApiTable', () => {
  let fixture: ComponentFixture<ServiceApiTable>;

  function api(overrides: Partial<ServiceApiOutputDto> = {}): ServiceApiOutputDto {
    return {
      name: 'orders.read',
      audience: 'https://orders.internal',
      displayName: 'Orders',
      ownerClientId: 'orders-service',
      exchangeTarget: true,
      external: false,
      disabled: false,
      builtIn: false,
      ...overrides,
    };
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ServiceApiTable],
      //#if (IncludeLocalization)
      providers: [...provideTranslocoTesting(['en'])],
      //#endif
    }).compileComponents();
    //#if (IncludeLocalization)
    const transloco = TestBed.inject(TranslocoService);
    transloco.setTranslation(globalEn, 'en');
    transloco.setTranslation(openAppEn, 'openApp/en');
    //#endif
    fixture = TestBed.createComponent(ServiceApiTable);
  });

  async function render(apis: ServiceApiOutputDto[]): Promise<HTMLElement> {
    fixture.componentRef.setInput('apis', apis);
    for (const block of await fixture.getDeferBlocks()) {
      await block.render(DeferBlockState.Complete);
    }
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('lays edit flat on wide screens and moves it into the menu on narrow ones', async () => {
    await page.viewport(1280, 800);
    onTestFinished(() => page.viewport(1280, 800));
    const host = await render([api()]);
    const edited: ServiceApiOutputDto[] = [];
    fixture.componentInstance.edit.subscribe((value) => edited.push(value));

    expect(host.querySelector('tbody [data-row-action="menu"]')).toBeNull();
    host.querySelector<HTMLButtonElement>('tbody [data-row-action="edit"]')!.click();
    expect(edited).toHaveLength(1);

    await page.viewport(390, 844);
    await expect.poll(() => host.querySelector('tbody [data-row-action="menu"]')).not.toBeNull();
    const trigger = host.querySelector<HTMLElement>('tbody [data-row-action="menu"]')!;
    expect(await readRowMenu(trigger, () => fixture.whenStable())).toEqual(['edit']);
  });

  // 名称独占一行，「内置」徽章放不下时折到下一行，不挤占名称
  it('gives the name the full width of the identity column', async () => {
    await page.viewport(1280, 800);
    const host = await render([
      api({ name: 'identity-service-api', displayName: 'Identity service API', builtIn: true }),
      api({ name: 'plain-api', displayName: 'Plain' }),
    ]);
    host.style.display = 'block';
    host.style.width = '356px';
    onTestFinished(() => host.removeAttribute('style'));

    // 收列前名称还是宽屏的宽度，等收到最窄档再量
    await expect
      .poll(() => host.querySelector('[data-table-fit]')?.getAttribute('data-table-fit'))
      .toBe('mobile');
    expect(host.querySelector('tbody .truncate.font-medium')!.clientWidth).toBeGreaterThanOrEqual(
      84,
    );
    // 「内置」写在次行，不另占一行
    const [builtIn, plain] = [...host.querySelectorAll('tbody tr')];
    // 末行没有下边框，差半个像素
    expect(
      builtIn.getBoundingClientRect().height - plain.getBoundingClientRect().height,
    ).toBeLessThan(1);
  });

  it('marks the built-in API and gives it no actions', async () => {
    await page.viewport(1800, 900);
    onTestFinished(() => page.viewport(1280, 800));
    const host = await render([
      api({ name: 'identity-api', builtIn: true }),
      api({ disabled: true }),
    ]);

    const [builtInRow, disabledRow] = Array.from(host.querySelectorAll('tbody tr'));
    expect(builtInRow.textContent).toContain('Built-in');
    expect(builtInRow.querySelector('[data-row-action="edit"]')).toBeNull();
    expect(disabledRow.textContent).toContain('Disabled');
    expect(disabledRow.querySelector('[data-row-action="edit"]')).not.toBeNull();
  });

  it('drops the action column while only built-in APIs are listed', async () => {
    const host = await render([api({ builtIn: true })]);
    expect(host.querySelector('th[data-column-type="actions"]')).toBeNull();
  });
});
