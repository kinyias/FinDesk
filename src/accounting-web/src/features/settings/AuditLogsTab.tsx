import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App,
  Button,
  Card,
  DatePicker,
  Form,
  Input,
  InputNumber,
  Modal,
  Select,
  Space,
  Switch,
  Table,
  Tag,
  Tooltip,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  DatabaseOutlined,
  DownloadOutlined,
  EyeOutlined,
  FileZipOutlined,
  HistoryOutlined,
  SafetyCertificateOutlined,
  SearchOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import type {
  AuditArchiveFileDto,
  AuditLogDto,
  UpdateAuditArchiveSettingsRequest,
} from '../../types/api';
import { formatAuditEntityLabel, formatBytes, formatDateTime } from '../../utils/formatters';
import { useDebouncedValue } from '../../utils/useDebouncedValue';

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
  const { message, modal } = App.useApp();
  const queryClient = useQueryClient();
  const [settingsForm] = Form.useForm<UpdateAuditArchiveSettingsRequest>();

  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs] | null>([
    dayjs().subtract(7, 'day').startOf('day'),
    dayjs().endOf('day'),
  ]);
  const [userName, setUserName] = useState<string | undefined>(undefined);
  const [machineName, setMachineName] = useState<string | undefined>(undefined);
  const [entityName, setEntityName] = useState<string | undefined>(undefined);
  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 500);
  const [page, setPage] = useState(1);
  const [selectedLog, setSelectedLog] = useState<AuditLogDto | null>(null);
  const [archiveModalOpen, setArchiveModalOpen] = useState(false);
  const [previewFileName, setPreviewFileName] = useState<string | null>(null);
  const [previewSearch, setPreviewSearch] = useState('');
  const debouncedPreviewSearch = useDebouncedValue(previewSearch, 500);

  const queryParams = useMemo(
    () => ({
      fromDate: dateRange ? dateRange[0].startOf('day').toISOString() : undefined,
      toDate: dateRange ? dateRange[1].endOf('day').toISOString() : undefined,
      userName,
      machineName,
      entityName,
      search: debouncedSearch.trim() || undefined,
      page,
      pageSize: 25,
    }),
    [dateRange, userName, machineName, entityName, debouncedSearch, page],
  );

  const auditQuery = useQuery({
    queryKey: ['audit-logs', queryParams],
    queryFn: () => apiEndpoints.getAuditLogs(queryParams),
  });

  const archiveStatusQuery = useQuery({
    queryKey: ['audit-archive-status'],
    queryFn: apiEndpoints.getAuditArchiveStatus,
  });

  const previewQuery = useQuery({
    queryKey: ['audit-archive-preview', previewFileName, debouncedPreviewSearch],
    queryFn: () =>
      apiEndpoints.previewAuditArchive(previewFileName!, debouncedPreviewSearch.trim() || undefined, 200),
    enabled: Boolean(previewFileName),
  });

  useEffect(() => {
    if (archiveModalOpen && archiveStatusQuery.data?.settings) {
      settingsForm.setFieldsValue(archiveStatusQuery.data.settings);
    }
  }, [archiveModalOpen, archiveStatusQuery.data, settingsForm]);

  const saveSettingsMutation = useMutation({
    mutationFn: apiEndpoints.updateAuditArchiveSettings,
    onSuccess: () => {
      message.success('Đã lưu cấu hình lưu trữ Nhật ký hệ thống.');
      void queryClient.invalidateQueries({ queryKey: ['audit-archive-status'] });
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Không thể lưu cấu hình lưu trữ nhật ký.'));
    },
  });

  const runArchiveMutation = useMutation({
    mutationFn: (overrideRetentionDays?: number) => apiEndpoints.runAuditArchive(overrideRetentionDays),
    onSuccess: (res) => {
      if (res.archived) {
        message.success(res.message);
      } else {
        message.info(res.message);
      }
      void queryClient.invalidateQueries({ queryKey: ['audit-archive-status'] });
      void queryClient.invalidateQueries({ queryKey: ['audit-logs'] });
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Lỗi khi chạy nén lưu trữ AuditLogs.'));
    },
  });

  const archiveStatus = archiveStatusQuery.data;
  const data = auditQuery.data;

  const handleConfirmRunArchive = () => {
    const retention = settingsForm.getFieldValue('retentionDays') ?? archiveStatus?.settings.retentionDays ?? 730;
    modal.confirm({
      title: 'Xác nhận nén & lưu trữ Nhật ký cũ',
      icon: <SafetyCertificateOutlined className="text-[#0070F4]" />,
      content: (
        <div className="space-y-1.5 text-xs text-slate-600 pt-1">
          <p className="m-0">
            Hệ thống sẽ gom các bản ghi nhật ký cũ hơn <strong>{retention} ngày</strong>, nén ra file{' '}
            <code>.zip</code> kèm <code>manifest.json</code>, kiểm tra đối chiếu mã{' '}
            <strong>SHA-256</strong> và số dòng 100% trước khi dọn bản ghi cũ khỏi PostgreSQL.
          </p>
          <p className="m-0 text-slate-500">
            Mọi file lưu trữ đều có thể tra cứu trực tiếp hoặc tải về bất cứ lúc nào.
          </p>
        </div>
      ),
      okText: 'Bắt đầu lưu trữ an toàn',
      cancelText: 'Hủy',
      onOk: async () => {
        await runArchiveMutation.mutateAsync(retention);
      },
    });
  };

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
      <Card size="small" className="border-slate-200 bg-slate-50/60">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs text-slate-600">
            <span className="flex items-center gap-1.5 font-medium text-slate-800">
              <DatabaseOutlined className="text-[#0070F4]" />
              <span>
                Bảng AuditLogs: <strong className="tabular-nums">{(archiveStatus?.totalAuditRows ?? 0).toLocaleString('vi-VN')}</strong> dòng (
                <strong className="tabular-nums">{formatBytes(archiveStatus?.auditTableSizeBytes)}</strong>)
              </span>
            </span>
            <span>
              Tổng DB: <strong className="tabular-nums text-slate-800">{formatBytes(archiveStatus?.databaseSizeBytes)}</strong>
            </span>
            <span>
              Ổ đĩa trống: <strong className="tabular-nums text-slate-800">{formatBytes(archiveStatus?.diskFreeBytes)}</strong>
            </span>
            {(archiveStatus?.eligibleRowsToArchive ?? 0) > 0 && (
              <Tag color="gold" className="m-0">
                Có {archiveStatus!.eligibleRowsToArchive.toLocaleString('vi-VN')} dòng cũ hơn{' '}
                {archiveStatus!.settings.retentionDays} ngày chờ nén lưu trữ
              </Tag>
            )}
          </div>

          <Space size={8}>
            <Tag color={archiveStatus?.settings.autoEnabled ? 'green' : 'default'} className="m-0">
              {archiveStatus?.settings.autoEnabled ? 'Tự động lưu trữ: Bật' : 'Tự động lưu trữ: Tắt'}
            </Tag>
            <Button
              size="small"
              icon={<FileZipOutlined />}
              onClick={() => setArchiveModalOpen(true)}
            >
              Lưu trữ & Dọn log cũ ({archiveStatus?.archives.length ?? 0})
            </Button>
          </Space>
        </div>
      </Card>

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

      <Modal
        title={
          <span className="flex items-center gap-2">
            <FileZipOutlined className="text-[#0070F4]" />
            <span>Quản lý lưu trữ Nhật ký hệ thống (AuditLog Archive)</span>
          </span>
        }
        open={archiveModalOpen}
        onCancel={() => setArchiveModalOpen(false)}
        width={880}
        footer={
          <Button onClick={() => setArchiveModalOpen(false)}>Đóng</Button>
        }
      >
        <div className="space-y-4 pt-1">
          <Alert
            type="info"
            showIcon
            icon={<SafetyCertificateOutlined />}
            message="Cơ chế Archive-First an toàn tuyệt đối (SHA-256 Verified)"
            description="Dữ liệu AuditLogs quá hạn chỉ bị dọn khỏi PostgreSQL sau khi đã nén thành công ra file .zip, đối chiếu khớp 100% số dòng & mã SHA-256 và tự động đồng bộ bản phụ (nếu cấu hình thư mục Backup phụ)."
          />

          <Form
            form={settingsForm}
            layout="vertical"
            size="small"
            onFinish={(vals) => saveSettingsMutation.mutate(vals)}
            className="bg-slate-50 border border-slate-200 rounded p-3"
          >
            <div className="grid grid-cols-1 md:grid-cols-12 gap-3 items-end">
              <div className="md:col-span-3">
                <Form.Item
                  name="autoEnabled"
                  label="Tự động nén lúc 02:30 hằng ngày"
                  valuePropName="checked"
                  className="mb-1"
                >
                  <Switch checkedChildren="Bật" unCheckedChildren="Tắt" />
                </Form.Item>
              </div>

              <div className="md:col-span-4">
                <Form.Item
                  name="retentionDays"
                  label="Giữ trong DB (tối thiểu 90 ngày)"
                  rules={[{ required: true, message: 'Nhập số ngày' }]}
                  className="mb-1"
                >
                  <InputNumber min={90} max={3650} className="w-full" addonAfter="ngày" />
                </Form.Item>
                <div className="flex gap-1 pt-0.5">
                  {[
                    { label: '1 năm', days: 365 },
                    { label: '2 năm', days: 730 },
                    { label: '3 năm', days: 1095 },
                  ].map((p) => (
                    <Button
                      key={p.days}
                      size="small"
                      type="link"
                      className="p-0 h-auto text-[11px]"
                      onClick={() => settingsForm.setFieldValue('retentionDays', p.days)}
                    >
                      {p.label}
                    </Button>
                  ))}
                </div>
              </div>

              <div className="md:col-span-5">
                <Form.Item
                  name="archiveDir"
                  label="Thư mục lưu file .zip trên máy chủ"
                  rules={[{ required: true, message: 'Nhập đường dẫn thư mục' }]}
                  className="mb-1"
                >
                  <Input placeholder="C:\ProgramData\FinDesk\AuditArchives" />
                </Form.Item>
              </div>
            </div>

            <div className="flex flex-wrap items-center justify-between gap-2 pt-2 border-t border-slate-200 mt-2">
              <div className="text-xs text-slate-500">
                Hiện có <strong>{(archiveStatus?.eligibleRowsToArchive ?? 0).toLocaleString('vi-VN')}</strong> bản ghi đủ điều kiện lưu trữ
                {archiveStatus?.oldestLogTimestamp && (
                  <> (log cũ nhất từ {formatDateTime(archiveStatus.oldestLogTimestamp)})</>
                )}
              </div>
              <Space size={8}>
                <Button
                  htmlType="submit"
                  loading={saveSettingsMutation.isPending}
                >
                  Lưu cấu hình
                </Button>
                <Button
                  type="primary"
                  icon={<FileZipOutlined />}
                  loading={runArchiveMutation.isPending}
                  onClick={handleConfirmRunArchive}
                >
                  Chạy nén lưu trữ ngay
                </Button>
              </Space>
            </div>
          </Form>

          <Table<AuditArchiveFileDto>
            size="small"
            bordered
            rowKey="fileName"
            loading={archiveStatusQuery.isLoading}
            dataSource={archiveStatus?.archives ?? []}
            pagination={{ pageSize: 6, size: 'small' }}
            locale={{ emptyText: 'Chưa có gói lưu trữ AuditLog nào.' }}
            className="findesk-compact-table"
            columns={[
              {
                title: 'Tên file lưu trữ',
                dataIndex: 'fileName',
                key: 'fileName',
                render: (name: string, r) => (
                  <div>
                    <div className="font-mono text-xs font-semibold text-slate-800">{name}</div>
                    {r.sha256 && (
                      <Tooltip title={`SHA-256: ${r.sha256}`}>
                        <span className="text-[11px] font-mono text-slate-400">
                          SHA256: {r.sha256.slice(0, 12)}…
                        </span>
                      </Tooltip>
                    )}
                  </div>
                ),
              },
              {
                title: 'Số dòng',
                dataIndex: 'recordCount',
                key: 'recordCount',
                width: 90,
                align: 'right',
                render: (n: number) => <span className="tabular-nums font-semibold">{n.toLocaleString('vi-VN')}</span>,
              },
              {
                title: 'Dung lượng',
                dataIndex: 'sizeBytes',
                key: 'sizeBytes',
                width: 95,
                align: 'right',
                render: (b: number) => <span className="tabular-nums text-xs">{formatBytes(b)}</span>,
              },
              {
                title: 'Ngày nén',
                dataIndex: 'createdAt',
                key: 'createdAt',
                width: 135,
                render: (iso: string) => <span className="tabular-nums text-xs">{formatDateTime(iso)}</span>,
              },
              {
                title: 'Bản phụ',
                dataIndex: 'hasSecondaryCopy',
                key: 'hasSecondaryCopy',
                width: 85,
                align: 'center',
                render: (ok: boolean) => (
                  <Tag color={ok ? 'green' : 'default'} className="m-0">
                    {ok ? 'Đã đồng bộ' : 'Chưa'}
                  </Tag>
                ),
              },
              {
                title: '',
                key: 'actions',
                width: 145,
                align: 'right',
                render: (_: unknown, r) => (
                  <Space size={4}>
                    <Button
                      size="small"
                      type="link"
                      icon={<EyeOutlined />}
                      onClick={() => {
                        setPreviewSearch('');
                        setPreviewFileName(r.fileName);
                      }}
                    >
                      Xem
                    </Button>
                    <Button
                      size="small"
                      type="link"
                      icon={<DownloadOutlined />}
                      onClick={() => void apiEndpoints.downloadAuditArchive(r.fileName)}
                    >
                      Tải
                    </Button>
                  </Space>
                ),
              },
            ]}
          />
        </div>
      </Modal>

      <Modal
        title={`Tra cứu gói lưu trữ: ${previewFileName ?? ''}`}
        open={Boolean(previewFileName)}
        onCancel={() => setPreviewFileName(null)}
        width={940}
        footer={
          <Button type="primary" onClick={() => setPreviewFileName(null)}>
            Đóng
          </Button>
        }
      >
        <div className="space-y-3 pt-1">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <Input
              size="small"
              allowClear
              prefix={<SearchOutlined className="text-slate-400" />}
              placeholder="Tìm người dùng, mã đối tượng, nội dung trong file nén..."
              value={previewSearch}
              onChange={(e) => setPreviewSearch(e.target.value)}
              className="max-w-md"
            />
            {previewQuery.data && (
              <span className="text-xs text-slate-500">
                Hiển thị <strong>{previewQuery.data.totalMatchedInPreview}</strong> dòng
                {previewQuery.data.truncated ? ' (giới hạn 200 dòng đầu)' : ''}
              </span>
            )}
          </div>

          <Table<AuditLogDto>
            size="small"
            bordered
            rowKey="id"
            loading={previewQuery.isLoading}
            dataSource={previewQuery.data?.items ?? []}
            pagination={{ pageSize: 15, size: 'small' }}
            scroll={{ x: 860 }}
            locale={{ emptyText: 'Không có bản ghi nào khớp từ khóa trong file nén.' }}
            className="findesk-compact-table"
            columns={columns}
          />
        </div>
      </Modal>
    </div>
  );
}
