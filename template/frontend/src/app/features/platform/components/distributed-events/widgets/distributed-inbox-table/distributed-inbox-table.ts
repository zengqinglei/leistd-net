import { ChangeDetectionStrategy, Component } from '@angular/core';

import {
  DistributedEventTable,
  EVENT_TABLE_ICONS,
  EVENT_TABLE_IMPORTS,
} from '../distributed-event-table/distributed-event-table';

/** 收件箱表；复用表格呈现，固定该类记录的列与操作。 */
@Component({
  selector: 'app-distributed-inbox-table',
  imports: EVENT_TABLE_IMPORTS,
  providers: [EVENT_TABLE_ICONS],
  templateUrl: '../distributed-event-table/distributed-event-table.html',
  host: { class: 'flex min-w-0 flex-col gap-6' },
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class DistributedInboxTable extends DistributedEventTable {
  protected override view(): 'inbox' {
    return 'inbox';
  }
  protected override columnsForView() {
    return [
      ...this.selectionColumns(),
      this.titleColumn(),
      this.dataColumn('consumer', 'text'),
      this.dataColumn('orderingKey', 'code'),
      this.statusColumn(),
      this.dataColumn('attempts', 'count', 'secondary'),
      this.dataColumn('next', 'datetime'),
      this.dataColumn('time', 'datetime'),
      this.actionsColumn(),
    ];
  }
}
