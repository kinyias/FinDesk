import { useEffect, useRef, useState } from 'react';
import { Button, Checkbox, Input, Popover, Space } from 'antd';
import {
  DownloadOutlined,
  PlusOutlined,
  SearchOutlined,
  SettingOutlined,
} from '@ant-design/icons';

export interface ColumnOption {
  key: string;
  label: string;
  locked?: boolean;
}

export interface TableToolbarProps {
  searchPlaceholder?: string;
  searchValue?: string;
  onSearchChange?: (value: string) => void;
  searchDebounceMs?: number;
  addLabel?: string;
  onAdd?: () => void;
  addDisabled?: boolean;
  exportLabel?: string;
  onExportExcel?: () => void;
  exportDisabled?: boolean;
  columnOptions?: ColumnOption[];
  visibleColumnKeys?: string[];
  onVisibleColumnsChange?: (keys: string[]) => void;
  extraActions?: React.ReactNode;
}

export function TableToolbar({
  searchPlaceholder = 'Tìm kiếm...',
  searchValue = '',
  onSearchChange,
  searchDebounceMs = 500,
  addLabel = 'Thêm mới',
  onAdd,
  addDisabled = false,
  exportLabel = 'Xuất Excel',
  onExportExcel,
  exportDisabled = false,
  columnOptions,
  visibleColumnKeys,
  onVisibleColumnsChange,
  extraActions,
}: TableToolbarProps) {
  const [localSearch, setLocalSearch] = useState(searchValue);
  const lastEmittedRef = useRef(searchValue);
  const timerRef = useRef<number | null>(null);
  const onSearchChangeRef = useRef(onSearchChange);
  onSearchChangeRef.current = onSearchChange;

  useEffect(() => {
    if (searchValue !== lastEmittedRef.current) {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
        timerRef.current = null;
      }
      lastEmittedRef.current = searchValue;
      setLocalSearch(searchValue);
    }
  }, [searchValue]);

  useEffect(() => {
    return () => {
      if (timerRef.current !== null) {
        window.clearTimeout(timerRef.current);
      }
    };
  }, []);

  const handleSearchInputChange = (nextValue: string) => {
    setLocalSearch(nextValue);

    if (timerRef.current !== null) {
      window.clearTimeout(timerRef.current);
      timerRef.current = null;
    }

    if (searchDebounceMs <= 0) {
      lastEmittedRef.current = nextValue;
      onSearchChangeRef.current?.(nextValue);
      return;
    }

    timerRef.current = window.setTimeout(() => {
      timerRef.current = null;
      lastEmittedRef.current = nextValue;
      onSearchChangeRef.current?.(nextValue);
    }, searchDebounceMs);
  };

  const columnSelectorContent =
    columnOptions && visibleColumnKeys && onVisibleColumnsChange ? (
      <div className="w-56 space-y-1.5 py-1">
        <div className="text-xs font-semibold text-slate-600 pb-1 border-b border-slate-100">
          Chọn cột hiển thị
        </div>
        {columnOptions.map((col) => {
          const checked = visibleColumnKeys.includes(col.key);
          return (
            <div key={col.key}>
              <Checkbox
                checked={checked}
                disabled={col.locked}
                onChange={(e) => {
                  if (e.target.checked) {
                    onVisibleColumnsChange([...visibleColumnKeys, col.key]);
                  } else {
                    onVisibleColumnsChange(
                      visibleColumnKeys.filter((k) => k !== col.key),
                    );
                  }
                }}
              >
                <span className="text-xs text-slate-700">{col.label}</span>
              </Checkbox>
            </div>
          );
        })}
      </div>
    ) : null;

  return (
    <div className="flex flex-wrap items-center justify-between gap-2.5 bg-white border border-slate-200 rounded-md px-3.5 py-2.5">
      <div className="flex-1 min-w-[220px] max-w-md">
        {onSearchChange && (
          <Input
            allowClear
            value={localSearch}
            onChange={(e) => handleSearchInputChange(e.target.value)}
            prefix={<SearchOutlined className="text-slate-400" />}
            placeholder={searchPlaceholder}
          />
        )}
      </div>

      <Space wrap size={8}>
        {extraActions}

        {onAdd && (
          <Button
            type="primary"
            icon={<PlusOutlined />}
            onClick={onAdd}
            disabled={addDisabled}
          >
            {addLabel}
          </Button>
        )}

        {onExportExcel && (
          <Button
            icon={<DownloadOutlined />}
            onClick={onExportExcel}
            disabled={exportDisabled}
          >
            {exportLabel}
          </Button>
        )}

        {columnSelectorContent && (
          <Popover
            trigger="click"
            placement="bottomRight"
            content={columnSelectorContent}
          >
            <Button icon={<SettingOutlined />}>Cột hiển thị</Button>
          </Popover>
        )}
      </Space>
    </div>
  );
}
