import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
//#if (IncludeLocalization)
import { TranslocoTestingModule } from '@jsverse/transloco';
//#endif
import { userEvent } from 'vitest/browser';

import { StatusSegmentFilter } from './status-segment-filter';

const LABELS = ['Pending', 'Processing', 'Completed', 'Closed'];

@Component({
  imports: [StatusSegmentFilter],
  template: `
    <div class="flex flex-wrap" [style.width.px]="width()">
      <app-status-segment-filter
        label="Status"
        [options]="options"
        [allLast]="allLast()"
        [value]="value()"
        (valueChange)="value.set($event)"
      />
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class Host {
  readonly options = LABELS.map((label) => ({ value: label.toLowerCase(), label }));
  readonly width = signal(900);
  readonly value = signal<string | null>(null);
  readonly allLast = signal(false);
}

describe('StatusSegmentFilter', () => {
  //#if (IncludeLocalization)
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
    });
  });

  //#endif
  it('moves segments that do not fit into the menu and brings them back when there is room', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.autoDetectChanges();
    const host = fixture.nativeElement as HTMLElement;
    const all = ['all', ...LABELS.map((label) => label.toLowerCase())];
    const values = () =>
      [...host.querySelectorAll<HTMLElement>('button[data-value]')].map(
        (button) => button.dataset['value'],
      );
    const more = () => host.querySelector<HTMLElement>('[data-testid="segments-more"]');
    await expect.poll(values).toEqual(all);
    expect(more()).toBeNull();

    fixture.componentInstance.width.set(260);
    await expect.poll(more).not.toBeNull();
    const row = host.querySelector<HTMLElement>('app-status-segment-filter')!;
    expect(row.scrollWidth).toBeLessThanOrEqual(row.clientWidth);
    expect(values()).toContain('all');

    onTestFinished(() => document.querySelector('.cdk-overlay-container')?.remove());
    await userEvent.click(more()!);
    const closed = () =>
      document.querySelector<HTMLElement>('hlm-dropdown-menu [data-value="closed"]');
    await expect.poll(closed).not.toBeNull();
    await userEvent.click(closed()!);
    // 选中的一段换到行内
    await expect.poll(values).toContain('closed');
    expect(fixture.componentInstance.value()).toBe('closed');

    fixture.componentInstance.width.set(900);
    await expect.poll(values).toEqual(all);
  });

  it('puts All at the end when the list has a narrower default', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.allLast.set(true);
    fixture.componentInstance.value.set('pending');
    fixture.autoDetectChanges();
    const buttons = () => [
      ...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('button[data-value]'),
    ];
    await expect
      .poll(() => buttons().map((button) => button.dataset['value']))
      .toEqual([...LABELS.map((label) => label.toLowerCase()), 'all']);

    buttons().at(-1)!.click();
    expect(fixture.componentInstance.value()).toBeNull();
  });
});
