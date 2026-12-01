import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Button, Card, DatePicker, Input, Modal, Select, Table, Tag } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { EyeOutlined, HistoryOutlined, SearchOutlined } from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import type { AuditLogDto } from '../../types/api';
import { formatAuditEntityLabel, formatDateTime } from '../../utils/formatters';

interface JsonDiffRow {
  field: string;
  before: string;
  after: string;
  changed: boolean;
}

function parseJsonFlatMap(raw: string | null): Record<string, string> {
  if (!raw) return {};
  try {
    const parsed = JSON.parse(raw) as unknown;
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return { value: String(parsed) };
    }
    const result: Record<string, string> = {};
    for (const [k, v] of Object.entries(parsed as Record<string, unknown>)) {
      result[k] =
        v === null || v === undefined
          ? '—'
          : typeof v === 'object'
            ? JSON.stringify(v)
            : String(v);
    }
    return result;
  } catch {
    return { raw };
  }
}

function buildDiffRows(beforeJson: string | null, afterJson: string | null): JsonDiffRow[] {
  const beforeMap = parseJsonFlatMap(beforeJson);
  const afterMap = parseJsonFlatMap(afterJson);
  const keys = Array.from(new Set([...Object.keys(beforeMap), ...Object.keys(afterMap)]));
  return keys.map((field) => {
    const before = beforeMap[field] ?? '—';
    const after = afterMap[field] ?? '—';
    return {
      field,
      before,
      after,
      changed: before !== after,
    };
  });
}

function summarizeAfterJson(raw: string | null): string {
  if (!raw) return '—';
  const map = parseJsonFlatMap(raw);
  const pairs = Object.entries(map)
    .slice(0, 3)
    .map(([k, v]) => `${k}: ${v}`);
  return pairs.length > 0 ? pairs.join(' · ') : '—';
}

export function AuditLogsTab() {
  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>([
    dayjs().subtract(7, 'day').startOf('day'),
    dayjs().endOf('day'),
  ]);
  const [userName, setUserName] = useState<string | undefined>(undefined);
  const [machineName, setMachineName] = useState<string | undefined>(undefined);
  const [entityName, setEntityName] = useState<string | undefined>(undefined);
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [selectedLog, setSelectedLog] = useState<AuditLogDto | null>(null);

  const queryParams = useMemo(
    () => ({
      fromDate: dateRange ? dateRange[0].startOf('day').toISOString() : undefined,
      toDate: dateRange ? dateRange[1].endOf('day').toISOString() : undefined,
      userName,
      machineName,
      entityName,
      search: search.trim() || undefined,
      page,
      pageSize: 25,
    }),
    [dateRange, userName, machineName, entityName, search, page],
  );

  const auditQuery = useQuery({
    queryKey: ['audit-logs', queryParams],
    queryFn: () => apiEndpoints.getAuditLogs(queryParams),
  });

  const data = auditQuery.data;

  const diffRows = useMemo(
    () => (selectedLog ? buildDiffRows(selectedLog.beforeJson, selectedLog.afterJson) : []),
    [selectedLog],
  );

  const columns: ColumnsType<AuditLogDto> = [
    {
      title: 'Thời gian',
      dataIndex: 'timestamp',
      key: 'timestamp',
      width: 145,
      render: (iso: string) => (
        <span className="tabular-nums text-xs text-slate-600">{formatDateTime(iso)}</span>
      ),
    },
    {
      title: 'Người thực hiện',
      dataIndex: 'userName',
      key: 'userName',
      width: 130,
      render: (u: string) => <span className="font-medium text-slate-900">{u}</span>,
    },
    {
      title: 'Máy trạm',
      dataIndex: 'machineName',
      key: 'machineName',
      width: 150,
      render: (m: string) => (
        <Tag color="default" className="m-0 font-mono text-[11px]">
          {m}
        </Tag>
      ),
    },
    {
      title: 'Nghiệp vụ / Đối tượng',
      key: 'entity',
      width: 195,
      render: (_: unknown, r) => (
        <div>
          <div className="text-xs font-semibold text-slate-800">{r.entityLabel}</div>
          <div className="text-[11px] text-slate-400 truncate max-w-[180px]">{r.entityId}</div>
        </div>
      ),
    },
    {
      title: 'Thao tác',
      dataIndex: 'action',
      key: 'action',
      width: 125,
      render: (action: string, r) => {
        const color =
          action === 'Cancel' || action === 'Delete' || action === 'Unlock'
            ? 'red'
            : action === 'Lock' || action === 'Restore'
              ? 'gold'
              : action === 'Create' || action === 'Complete'
                ? 'green'
                : 'blue';
        return (
          <Tag color={color} className="m-0">
            {r.actionLabel}
          </Tag>
        );
      },
    },
    {
      title: 'Nội dung tóm tắt',
      key: 'summary',
      render: (_: unknown, r) => (
        <span className="text-xs text-slate-600 truncate block max-w-[320px]">
          {summarizeAfterJson(r.afterJson ?? r.beforeJson)}
        </span>
      ),
    },
    {
      title: '',
      key: 'diff',
      width: 95,
      align: 'right',
      render: (_: unknown, r) => (
        <Button
          size="small"
          type="link"
          icon={<EyeOutlined />}
          onClick={() => setSelectedLog(r)}
        >
          Chi tiết
        </Button>
      ),
    },
  ];

  return (
    <div className="space-y-3">
      <Card size="small" className="border-slate-200">
        <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-2.5">
          <DatePicker.RangePicker
            size="small"
            format="DD/MM/YYYY"
            value={dateRange}
            onChange={(vals) => {
              setPage(1);
              setDateRange(vals && vals[0] && vals[1] ? [vals[0], vals[1]] : null);
            }}
          />

          <Select
            size="small"
            allowClear
            placeholder="Tất cả người dùng"
            value={userName}
            onChange={(v) => {
              setPage(1);
              setUserName(v);
            }}
            options={(data?.availableUsers ?? []).map((u) => ({ label: u, value: u }))}
          />

          <Select
            size="small"
            allowClear
            placeholder="Tất cả máy trạm"
            value={machineName}
            onChange={(v) => {
              setPage(1);
              setMachineName(v);
            }}
            options={(data?.availableMachines ?? []).map((m) => ({ label: m, value: m }))}
          />

          <Select
            size="small"
            allowClear
            placeholder="Loại nghiệp vụ"
            value={entityName}
            onChange={(v) => {
              setPage(1);
              setEntityName(v);
            }}
            options={(data?.availableEntities ?? []).map((e) => ({
              label: formatAuditEntityLabel(e),
              value: e,
            }))}
          />

          <Input
            size="small"
            allowClear
            prefix={<SearchOutlined className="text-slate-400" />}
            placeholder="Tìm mã chứng từ / nội dung..."
            value={search}
            onChange={(e) => {
              setPage(1);
              setSearch(e.target.value);
            }}
          />
        </div>
      </Card>

      <Card
        size="small"
        className="border-slate-200"
        title={
          <div className="flex items-center justify-between">
            <span className="text-sm font-semibold flex items-center gap-1.5">
              <HistoryOutlined className="text-[#0070F4]" />
              <span>Nhật ký hoạt động hệ thống</span>
            </span>
            <span className="text-xs text-slate-500 tabular-nums">
              {data?.totalCount ?? 0} bản ghi
            </span>
          </div>
        }
      >
        <CompactDataTable<AuditLogDto>
          rowKey="id"
          loading={auditQuery.isLoading}
          dataSource={data?.items ?? []}
          columns={columns}
          scroll={{ x: 960 }}
          pagination={{
            size: 'small',
            current: page,
            pageSize: 25,
            total: data?.totalCount ?? 0,
            onChange: (p) => setPage(p),
          }}
          locale={{ emptyText: 'Chưa có bản ghi nhật ký phù hợp bộ lọc.' }}
        />
      </Card>

      <Modal
        title={
          selectedLog
            ? `Chi tiết thay đổi: ${selectedLog.entityLabel} — ${selectedLog.actionLabel}`
            : 'Chi tiết nhật ký thao tác'
        }
        open={Boolean(selectedLog)}
        onCancel={() => setSelectedLog(null)}
        width={760}
        footer={
          <Button type="primary" onClick={() => setSelectedLog(null)}>
            Đóng
          </Button>
        }
      >
        {selectedLog && (
          <div className="space-y-3 pt-1">
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 bg-slate-50 border border-slate-200 rounded p-2.5 text-xs">
              <div>
                <div className="text-slate-500">Người thao tác</div>
                <div className="font-semibold text-slate-900">{selectedLog.userName}</div>
              </div>
              <div>
                <div className="text-slate-500">Máy trạm</div>
                <div className="font-mono font-medium text-slate-800">{selectedLog.machineName}</div>
              </div>
              <div>
                <div className="text-slate-500">Thời gian</div>
                <div className="tabular-nums text-slate-800">{formatDateTime(selectedLog.timestamp)}</div>
              </div>
              <div>
                <div className="text-slate-500">Mã đối tượng</div>
                <div className="font-mono text-[11px] truncate text-slate-700">
                  {selectedLog.entityId}
                </div>
              </div>
            </div>

            <Table<JsonDiffRow>
              size="small"
              bordered
              rowKey="field"
              pagination={false}
              dataSource={diffRows}
              locale={{ emptyText: 'Không có dữ liệu Trước / Sau chi tiết.' }}
              className="findesk-compact-table"
              columns={[
                {
                  title: 'Trường dữ liệu',
                  dataIndex: 'field',
                  key: 'field',
                  width: 190,
                  render: (f: string) => <code className="text-xs font-semibold">{f}</code>,
                },
                {
                  title: 'Giá trị trước',
                  dataIndex: 'before',
                  key: 'before',
                  render: (val: string, r) => (
                    <span
                      className={`text-xs break-all ${
                        r.changed && val !== '—'
                          ? 'bg-red-50 text-red-700 px-1.5 py-0.5 rounded inline-block'
                          : 'text-slate-500'
                      }`}
                    >
                      {val}
                    </span>
                  ),
                },
                {
                  title: 'Giá trị sau',
                  dataIndex: 'after',
                  key: 'after',
                  render: (val: string, r) => (
                    <span
                      className={`text-xs break-all ${
                        r.changed && val !== '—'
                          ? 'bg-emerald-50 text-emerald-700 font-medium px-1.5 py-0.5 rounded inline-block'
                          : 'text-slate-700'
                      }`}
                    >
                      {val}
                    </span>
                  ),
                },
              ]}
            />
          </div>
        )}
      </Modal>
    </div>
  );
}
