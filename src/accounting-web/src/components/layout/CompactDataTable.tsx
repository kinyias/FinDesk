import { Table, type TableProps } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { formatQty, formatVnd } from '../../utils/formatters';

export interface CompactDataTableProps<T extends object> extends TableProps<T> {
  visibleColumnKeys?: string[];
}

/**
 * Bảng dữ liệu mật độ cao phong cách KiotViet:
 * hỗ trợ lọc cột động, Expandable Row và căn phải tabular-nums cho số liệu tiền tệ.
 */
export function CompactDataTable<T extends object>({
  columns,
  visibleColumnKeys,
  className = '',
  pagination,
  ...rest
}: CompactDataTableProps<T>) {
  const filteredColumns: ColumnsType<T> | undefined =
    columns && visibleColumnKeys
      ? columns.filter((col) => {
          const key = String(col.key ?? '');
          return !key || visibleColumnKeys.includes(key);
        })
      : columns;

  return (
    <div className="bg-white border border-slate-200 rounded-md overflow-x-auto">
      <Table<T>
        size="small"
        columns={filteredColumns}
        className={`findesk-compact-table ${className}`}
        pagination={
          pagination === false
            ? false
            : {
                size: 'small',
                showSizeChanger: true,
                pageSizeOptions: ['20', '50', '100'],
                defaultPageSize: 20,
                showTotal: (total, range) =>
                  `${range[0]}–${range[1]} / ${total} dòng`,
                ...pagination,
              }
        }
        {...rest}
      />
    </div>
  );
}

export function renderMoneyCell(
  value: number | string | null | undefined,
  options?: { strong?: boolean; muted?: boolean },
) {
  return (
    <span
      className={`tabular-nums inline-block text-right w-full ${
        options?.strong ? 'font-semibold text-slate-900' : 'font-medium text-slate-800'
      } ${options?.muted ? 'text-slate-500' : ''}`}
    >
      {formatVnd(value)}
    </span>
  );
}

export function renderQtyCell(value: number | string | null | undefined) {
  return (
    <span className="tabular-nums inline-block text-right w-full font-medium text-slate-800">
      {formatQty(value)}
    </span>
  );
}
