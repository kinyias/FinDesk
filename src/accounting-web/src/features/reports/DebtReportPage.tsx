import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import {
  Button,
  Card,
  Checkbox,
  DatePicker,
  Drawer,
  Segmented,
  Space,
  Spin,
  Table,
  Tag,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  DollarOutlined,
  DownloadOutlined,
  FileSearchOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { useAuthStore } from '../../stores/useAuthStore';
import {
  CompactDataTable,
  renderMoneyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar } from '../../components/layout/TableToolbar';
import type {
  DebtLedgerEntryDto,
  DebtSummaryRowDto,
  DebtType,
  PartnerDto,
} from '../../types/api';
import { formatDateTime, formatVnd } from '../../utils/formatters';
import { DebtSettlementModal } from '../cashbook/DebtSettlementModal';

export function DebtReportPage() {
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const [debtType, setDebtType] = useState<DebtType>('Receivable');
  const effectiveDebtType: DebtType = canViewCost ? debtType : 'Receivable';
  const [dateRange, setDateRange] = useState<[Dayjs, Dayjs]>([
    dayjs().startOf('month'),
    dayjs().endOf('day'),
  ]);
  const [onlyWithBalance, setOnlyWithBalance] = useState(false);
  const [search, setSearch] = useState('');

  const [selectedPartnerRow, setSelectedPartnerRow] = useState<DebtSummaryRowDto | null>(null);
  const [settleModalPartner, setSettleModalPartner] = useState<PartnerDto | null>(null);

  const queryParams = useMemo(
    () => ({
      debtType: effectiveDebtType,
      fromDate: dateRange[0].startOf('day').toISOString(),
      toDate: dateRange[1].endOf('day').toISOString(),
      onlyWithBalance,
      search: search.trim() || undefined,
    }),
    [effectiveDebtType, dateRange, onlyWithBalance, search],
  );

  const summaryQuery = useQuery({
    queryKey: ['debt-summary-report', queryParams],
    queryFn: () => apiEndpoints.getDebtSummaryReport(queryParams),
  });

  const ledgerQuery = useQuery({
    queryKey: [
      'partner-debt-ledger',
      selectedPartnerRow?.partnerId,
      effectiveDebtType,
      queryParams.fromDate,
      queryParams.toDate,
    ],
    queryFn: () =>
      apiEndpoints.getPartnerDebtLedger(selectedPartnerRow!.partnerId, {
        debtType: effectiveDebtType,
        fromDate: queryParams.fromDate,
        toDate: queryParams.toDate,
      }),
    enabled: Boolean(selectedPartnerRow?.partnerId),
  });

  const handleOpenSettlementFromDrawer = async () => {
    if (!selectedPartnerRow) return;
    const partners = await apiEndpoints.getPartners({ search: selectedPartnerRow.partnerCode });
    const exact = partners.find((p) => p.id === selectedPartnerRow.partnerId) ?? null;
    if (exact) {
      setSettleModalPartner(exact);
    }
  };

  const columns: ColumnsType<DebtSummaryRowDto> = [
    {
      title: 'Mã đối tác',
      dataIndex: 'partnerCode',
      key: 'partnerCode',
      width: 120,
      render: (code: string, row) => (
        <button
          type="button"
          className="font-semibold text-[#0070F4] hover:underline bg-transparent border-0 p-0 cursor-pointer"
          onClick={() => setSelectedPartnerRow(row)}
        >
          {code}
        </button>
      ),
    },
    {
      title: 'Tên đối tác',
      dataIndex: 'partnerName',
      key: 'partnerName',
      render: (name: string, row) => (
        <button
          type="button"
          className="text-left bg-transparent border-0 p-0 cursor-pointer group"
          onClick={() => setSelectedPartnerRow(row)}
        >
          <div className="font-medium text-slate-900 group-hover:text-[#0070F4]">{name}</div>
          <div className="text-[11px] text-slate-500">
            {row.partnerTypeLabel}
            {row.phone ? ` · ${row.phone}` : ''}
          </div>
        </button>
      ),
    },
    {
      title: <div className="text-right">Nợ đầu kỳ</div>,
      dataIndex: 'openingDebt',
      key: 'openingDebt',
      width: 145,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
    },
    {
      title: <div className="text-right">Phát sinh tăng</div>,
      dataIndex: 'periodIncrease',
      key: 'periodIncrease',
      width: 145,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
    },
    {
      title: <div className="text-right">Phát sinh giảm</div>,
      dataIndex: 'periodDecrease',
      key: 'periodDecrease',
      width: 145,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
    },
    {
      title: <div className="text-right">Nợ cuối kỳ</div>,
      dataIndex: 'closingDebt',
      key: 'closingDebt',
      width: 155,
      align: 'right',
      render: (v: number) => (
        <span
          className={`tabular-nums font-bold ${
            v > 0 ? 'text-red-600' : v < 0 ? 'text-emerald-700' : 'text-slate-400'
          }`}
        >
          {formatVnd(v)}
        </span>
      ),
    },
    {
      title: '',
      key: 'actions',
      width: 110,
      align: 'right',
      render: (_: unknown, row) => (
        <Button
          size="small"
          type="link"
          icon={<FileSearchOutlined />}
          onClick={() => setSelectedPartnerRow(row)}
        >
          Sổ chi tiết
        </Button>
      ),
    },
  ];

  const ledgerColumns: ColumnsType<DebtLedgerEntryDto> = [
    {
      title: 'Ngày chứng từ',
      dataIndex: 'transactionDate',
      key: 'transactionDate',
      width: 135,
      render: (d: string) => (
        <span className="tabular-nums text-xs text-slate-600">{formatDateTime(d)}</span>
      ),
    },
    {
      title: 'Mã chứng từ',
      dataIndex: 'refCode',
      key: 'refCode',
      width: 145,
      render: (code: string, r) => (
        <div>
          <div className="font-semibold text-[#0070F4]">{code}</div>
          <div className="text-[11px] text-slate-500">{r.refTypeLabel}</div>
        </div>
      ),
    },
    {
      title: 'Diễn giải',
      dataIndex: 'notes',
      key: 'notes',
      render: (n: string | null) => <span className="text-xs text-slate-700">{n || '—'}</span>,
    },
    {
      title: <div className="text-right">Tăng (+)</div>,
      dataIndex: 'increaseAmount',
      key: 'increaseAmount',
      width: 120,
      align: 'right',
      render: (v: number) => renderMoneyCell(v, { muted: v === 0 }),
    },
    {
      title: <div className="text-right">Giảm (-)</div>,
      dataIndex: 'decreaseAmount',
      key: 'decreaseAmount',
      width: 120,
      align: 'right',
      render: (v: number) =>
        v > 0 ? (
          <span className="tabular-nums text-emerald-700 font-medium">{formatVnd(v)}</span>
        ) : (
          <span className="tabular-nums text-slate-400">0 ₫</span>
        ),
    },
    {
      title: <div className="text-right">Số dư lũy kế</div>,
      dataIndex: 'runningBalance',
      key: 'runningBalance',
      width: 135,
      align: 'right',
      render: (v: number) => (
        <span className={`tabular-nums font-bold ${v > 0 ? 'text-slate-900' : 'text-emerald-700'}`}>
          {formatVnd(v)}
        </span>
      ),
    },
  ];

  const report = summaryQuery.data;
  const ledger = ledgerQuery.data;

  return (
    <ManagementPageShell
      title="Báo cáo Công nợ Phải thu & Phải trả"
      subtitle="Tổng hợp số dư đầu kỳ, phát sinh trong kỳ, cuối kỳ và sổ chi tiết đối chiếu theo từng đối tác."
      headerExtra={
        canViewCost ? (
          <Segmented
            value={effectiveDebtType}
            onChange={(val) => {
              setDebtType(val as DebtType);
              setSelectedPartnerRow(null);
            }}
            options={[
              { label: 'Phải thu Khách hàng', value: 'Receivable' },
              { label: 'Phải trả Nhà cung cấp', value: 'Payable' },
            ]}
          />
        ) : undefined
      }
      filterTitle="Lọc Báo cáo"
      onResetFilters={() => {
        setDateRange([dayjs().startOf('month'), dayjs().endOf('day')]);
        setOnlyWithBalance(false);
        setSearch('');
      }}
      filters={
        <>
          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Khoảng ngày</div>
            <DatePicker.RangePicker
              size="small"
              allowClear={false}
              className="w-full"
              format="DD/MM/YYYY"
              value={dateRange}
              onChange={(vals) => {
                if (vals && vals[0] && vals[1]) {
                  setDateRange([vals[0], vals[1]]);
                }
              }}
            />
            <div className="flex flex-wrap gap-1 mt-2">
              <Button
                size="small"
                onClick={() => setDateRange([dayjs().startOf('month'), dayjs().endOf('day')])}
              >
                Tháng này
              </Button>
              <Button
                size="small"
                onClick={() => {
                  const prev = dayjs().subtract(1, 'month');
                  setDateRange([prev.startOf('month'), prev.endOf('month')]);
                }}
              >
                Tháng trước
              </Button>
              <Button
                size="small"
                onClick={() => setDateRange([dayjs().startOf('year'), dayjs().endOf('day')])}
              >
                Năm nay
              </Button>
            </div>
          </div>

          <div>
            <Checkbox
              checked={onlyWithBalance}
              onChange={(e) => setOnlyWithBalance(e.target.checked)}
              className="text-xs text-slate-700"
            >
              Chỉ hiện đối tác có số dư cuối kỳ khác 0
            </Checkbox>
          </div>
        </>
      }
      toolbar={
        <div className="space-y-3">
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3">
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Tổng nợ đầu kỳ</div>
              <div className="text-base font-bold text-slate-800 tabular-nums mt-0.5">
                {formatVnd(report?.totalOpeningDebt ?? 0)}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Phát sinh tăng trong kỳ</div>
              <div className="text-base font-bold text-amber-700 tabular-nums mt-0.5">
                {formatVnd(report?.totalPeriodIncrease ?? 0)}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="text-xs text-slate-500">Phát sinh giảm (Thu/Chi/Trả)</div>
              <div className="text-base font-bold text-emerald-700 tabular-nums mt-0.5">
                {formatVnd(report?.totalPeriodDecrease ?? 0)}
              </div>
            </Card>
            <Card size="small" className="border-slate-200">
              <div className="flex items-center justify-between">
                <span className="text-xs text-slate-500">Tổng nợ cuối kỳ</span>
                {report?.isReconciled && (
                  <Tag color="green" icon={<CheckCircleOutlined />} className="m-0 text-[10px]">
                    Khớp sổ cái
                  </Tag>
                )}
              </div>
              <div className="text-base font-bold text-[#0070F4] tabular-nums mt-0.5">
                {formatVnd(report?.totalClosingDebt ?? 0)}
              </div>
            </Card>
          </div>

          <TableToolbar
            searchPlaceholder="Tìm theo mã đối tác, tên đối tác, SĐT..."
            searchValue={search}
            onSearchChange={setSearch}
            onExportExcel={() => void apiEndpoints.exportDebtSummaryExcel(queryParams)}
          />
        </div>
      }
    >
      <CompactDataTable<DebtSummaryRowDto>
        rowKey="partnerId"
        loading={summaryQuery.isLoading}
        columns={columns}
        dataSource={report?.items ?? []}
        locale={{ emptyText: 'Không có số liệu công nợ phù hợp bộ lọc.' }}
      />

      <Drawer
        title={
          selectedPartnerRow
            ? `Sổ chi tiết công nợ — ${selectedPartnerRow.partnerCode} · ${selectedPartnerRow.partnerName}`
            : 'Sổ chi tiết công nợ'
        }
        open={Boolean(selectedPartnerRow)}
        onClose={() => setSelectedPartnerRow(null)}
        width={900}
        extra={
          selectedPartnerRow && (
            <Space size={8}>
              <Button
                size="small"
                type="primary"
                icon={<DollarOutlined />}
                onClick={() => void handleOpenSettlementFromDrawer()}
              >
                {debtType === 'Receivable' ? 'Thu nợ' : 'Trả nợ'}
              </Button>
              <Button
                size="small"
                icon={<DownloadOutlined />}
                onClick={() =>
                  void apiEndpoints.exportPartnerLedgerExcel(selectedPartnerRow.partnerId, {
                    debtType,
                    fromDate: queryParams.fromDate,
                    toDate: queryParams.toDate,
                  })
                }
              >
                Xuất đối chiếu Excel
              </Button>
            </Space>
          )
        }
      >
        {ledgerQuery.isLoading ? (
          <div className="py-12 flex items-center justify-center gap-2 text-xs text-slate-500">
            <Spin size="small" />
            <span>Đang tải sổ chi tiết công nợ...</span>
          </div>
        ) : ledger ? (
          <div className="space-y-3">
            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2.5 bg-slate-50 border border-slate-200 rounded p-3 text-xs">
              <div>
                <div className="text-slate-500">Dư nợ đầu kỳ</div>
                <div className="font-bold text-slate-800 tabular-nums mt-0.5">
                  {formatVnd(ledger.openingDebt)}
                </div>
              </div>
              <div>
                <div className="text-slate-500">Phát sinh tăng</div>
                <div className="font-bold text-amber-700 tabular-nums mt-0.5">
                  +{formatVnd(ledger.periodIncrease)}
                </div>
              </div>
              <div>
                <div className="text-slate-500">Phát sinh giảm</div>
                <div className="font-bold text-emerald-700 tabular-nums mt-0.5">
                  -{formatVnd(ledger.periodDecrease)}
                </div>
              </div>
              <div>
                <div className="text-slate-500">Dư nợ cuối kỳ</div>
                <div className="font-bold text-[#0070F4] tabular-nums mt-0.5">
                  {formatVnd(ledger.closingDebt)}
                </div>
              </div>
            </div>

            <Table<DebtLedgerEntryDto>
              size="small"
              rowKey="id"
              pagination={{ pageSize: 50, size: 'small' }}
              dataSource={ledger.entries}
              columns={ledgerColumns}
              locale={{ emptyText: 'Không có chứng từ phát sinh trong khoảng thời gian đã chọn.' }}
              className="border border-slate-200 rounded findesk-compact-table"
            />
          </div>
        ) : null}
      </Drawer>

      <DebtSettlementModal
        partner={settleModalPartner}
        initialDebtType={debtType}
        open={Boolean(settleModalPartner)}
        onClose={() => setSettleModalPartner(null)}
        onSuccess={() => {
          void summaryQuery.refetch();
          void ledgerQuery.refetch();
        }}
      />
    </ManagementPageShell>
  );
}
