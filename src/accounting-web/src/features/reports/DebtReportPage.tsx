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
  Switch,
  Table,
  Tag,
  Tooltip,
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
import { formatDateTime, formatQty, formatUnitPrice, formatVnd } from '../../utils/formatters';
import { DebtSettlementModal } from '../cashbook/DebtSettlementModal';

type LedgerDisplayRowKind = 'opening' | 'item' | 'discount' | 'extraCost' | 'summary';

interface LedgerDisplayRow {
  rowKey: string;
  kind: LedgerDisplayRowKind;
  groupIndex: number; // -1 for opening
  isFirstInGroup: boolean;
  isLastInGroup: boolean;
  stt: number | null;
  transactionDate: string | null;
  refCode: string | null;
  refTypeLabel: string | null;
  productSku: string | null;
  description: string;
  lineSubNote: string | null;
  colorOrSpec: string | null;
  unitName: string | null;
  quantity: number | null;
  unitPrice: number | null;
  increaseAmount: number | null;
  decreaseAmount: number | null;
  runningBalance: number | null;
  notes: string | null;
}

function formatShortDate(iso: string | null | undefined): string {
  if (!iso) return '';
  return dayjs(iso).format('DD/MM/YYYY');
}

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
  const [showInvoiceItems, setShowInvoiceItems] = useState(true);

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
      title: 'Mã hàng',
      dataIndex: 'productSku',
      key: 'productSku',
      width: 112,
      render: (v: string | null) =>
        v ? <span className="text-xs font-mono text-slate-600">{v}</span> : null,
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

  const isReceivable = effectiveDebtType === 'Receivable';
  const increaseLabel = isReceivable ? 'Phát sinh nợ' : 'Phát sinh tăng';
  const decreaseLabel = isReceivable ? 'Phát sinh có' : 'Phát sinh giảm';

  const ledgerDisplayRows = useMemo<LedgerDisplayRow[]>(() => {
    if (!ledger) return [];

    const rows: LedgerDisplayRow[] = [
      {
        rowKey: 'opening-balance',
        kind: 'opening',
        groupIndex: -1,
        isFirstInGroup: true,
        isLastInGroup: true,
        stt: null,
        transactionDate: null,
        refCode: null,
        refTypeLabel: null,
        productSku: null,
        description: 'Nợ đầu kỳ',
        lineSubNote: null,
        colorOrSpec: null,
        unitName: null,
        quantity: null,
        unitPrice: null,
        increaseAmount: null,
        decreaseAmount: null,
        runningBalance: ledger.openingDebt,
        notes: null,
      },
    ];

    ledger.entries.forEach((entry, idx) => {
      const hasItems = Boolean(entry.items && entry.items.length > 0);
      const isIncrease = entry.increaseAmount > 0;

      if (hasItems && entry.items) {
        const groupRows: LedgerDisplayRow[] = [];

        entry.items.forEach((item, itemIdx) => {
          const isFirst = itemIdx === 0;
          groupRows.push({
            rowKey: `${entry.id}-item-${item.id}`,
            kind: 'item',
            groupIndex: idx,
            isFirstInGroup: isFirst,
            isLastInGroup: false,
            stt: isFirst ? idx + 1 : null,
            transactionDate: isFirst ? entry.transactionDate : null,
            refCode: isFirst ? entry.refCode : null,
            refTypeLabel: isFirst ? entry.refTypeLabel : null,
            productSku: item.productSku || null,
            description: item.productName,
            lineSubNote:
              item.discountAmount > 0 ? `CK dòng: -${formatVnd(item.discountAmount)}` : null,
            colorOrSpec: item.specification?.trim() || null,
            unitName: item.unitName || null,
            quantity: item.quantity,
            unitPrice: item.unitPrice,
            increaseAmount: isIncrease ? item.totalLineAmount : null,
            decreaseAmount: !isIncrease && entry.decreaseAmount > 0 ? item.totalLineAmount : null,
            runningBalance: isFirst ? entry.runningBalance : null,
            notes: item.notes?.trim() || null,
          });
        });

        const invDiscount = entry.invoiceDiscount ?? 0;
        if (invDiscount > 0) {
          groupRows.push({
            rowKey: `${entry.id}-discount`,
            kind: 'discount',
            groupIndex: idx,
            isFirstInGroup: false,
            isLastInGroup: false,
            stt: null,
            transactionDate: null,
            refCode: null,
            refTypeLabel: null,
            productSku: null,
            description: 'Chiết khấu hóa đơn',
            lineSubNote: null,
            colorOrSpec: null,
            unitName: null,
            quantity: null,
            unitPrice: null,
            increaseAmount: isIncrease ? -invDiscount : null,
            decreaseAmount: !isIncrease ? -invDiscount : null,
            runningBalance: null,
            notes: null,
          });
        }

        const invExtraCost = entry.invoiceExtraCost ?? 0;
        if (invExtraCost > 0) {
          groupRows.push({
            rowKey: `${entry.id}-extra-cost`,
            kind: 'extraCost',
            groupIndex: idx,
            isFirstInGroup: false,
            isLastInGroup: false,
            stt: null,
            transactionDate: null,
            refCode: null,
            refTypeLabel: null,
            productSku: null,
            description: 'Chi phí nhập thêm',
            lineSubNote: null,
            colorOrSpec: null,
            unitName: null,
            quantity: null,
            unitPrice: null,
            increaseAmount: isIncrease ? invExtraCost : null,
            decreaseAmount: !isIncrease ? invExtraCost : null,
            runningBalance: null,
            notes: null,
          });
        }

        if (groupRows.length > 0) {
          groupRows[groupRows.length - 1].isLastInGroup = true;
          rows.push(...groupRows);
        }
      } else {
        rows.push({
          rowKey: entry.id,
          kind: 'summary',
          groupIndex: idx,
          isFirstInGroup: true,
          isLastInGroup: true,
          stt: idx + 1,
          transactionDate: entry.transactionDate,
          refCode: entry.refCode,
          refTypeLabel: entry.refTypeLabel,
          productSku: null,
          description: entry.notes || entry.refTypeLabel,
          lineSubNote: null,
          colorOrSpec: null,
          unitName: null,
          quantity: null,
          unitPrice: null,
          increaseAmount: entry.increaseAmount > 0 ? entry.increaseAmount : null,
          decreaseAmount: entry.decreaseAmount > 0 ? entry.decreaseAmount : null,
          runningBalance: entry.runningBalance,
          notes: null,
        });
      }
    });

    return rows;
  }, [ledger]);

  const detailedLedgerColumns: ColumnsType<LedgerDisplayRow> = [
    {
      title: 'STT',
      dataIndex: 'stt',
      key: 'stt',
      width: 48,
      align: 'center',
      render: (v: number | null) =>
        v !== null ? <span className="tabular-nums text-xs font-medium text-slate-700">{v}</span> : null,
    },
    {
      title: 'Ngày',
      dataIndex: 'transactionDate',
      key: 'transactionDate',
      width: 96,
      align: 'center',
      render: (d: string | null, row) => {
        if (!d) return null;
        return (
          <Tooltip title={`${formatDateTime(d)}${row.refCode ? ` · ${row.refCode}` : ''}`}>
            <div className="leading-tight">
              <div className="tabular-nums text-xs text-slate-800">{formatShortDate(d)}</div>
              {row.refCode && (
                <div className="text-[10px] font-medium text-[#0070F4] truncate">{row.refCode}</div>
              )}
            </div>
          </Tooltip>
        );
      },
    },
    {
      title: 'Mã hàng',
      dataIndex: 'productSku',
      key: 'productSku',
      width: 112,
      render: (v: string | null) =>
        v ? <span className="text-xs font-mono text-slate-600">{v}</span> : null,
    },
    {
      title: 'Diễn giải',
      dataIndex: 'description',
      key: 'description',
      render: (desc: string, row) => {
        if (row.kind === 'opening') {
          return <div className="font-bold italic text-center text-slate-800">{desc}</div>;
        }
        if (row.kind === 'discount' || row.kind === 'extraCost') {
          return <span className="italic text-xs text-slate-600">{desc}</span>;
        }
        return (
          <div>
            <div
              className={`text-xs ${
                row.kind === 'summary' ? 'font-medium text-slate-800' : 'text-slate-900'
              }`}
            >
              {desc}
            </div>
            {row.lineSubNote && (
              <div className="text-[10.5px] text-amber-700">{row.lineSubNote}</div>
            )}
          </div>
        );
      },
    },
    {
      title: 'Quy cách',
      dataIndex: 'colorOrSpec',
      key: 'colorOrSpec',
      width: 140,
      align: 'center',
      render: (v: string | null) =>
        v ? <span className="text-xs text-slate-700">{v}</span> : null,
    },
    {
      title: 'Chủng loại',
      dataIndex: 'unitName',
      key: 'unitName',
      width: 82,
      align: 'center',
      render: (v: string | null) =>
        v ? <span className="text-xs text-slate-700">{v}</span> : null,
    },
    {
      title: <div className="text-right">Số lượng</div>,
      dataIndex: 'quantity',
      key: 'quantity',
      width: 78,
      align: 'right',
      render: (v: number | null) =>
        v !== null ? (
          <span className="tabular-nums text-xs text-slate-800">{formatQty(v)}</span>
        ) : null,
    },
    {
      title: <div className="text-right">Đơn giá</div>,
      dataIndex: 'unitPrice',
      key: 'unitPrice',
      width: 105,
      align: 'right',
      render: (v: number | null) =>
        v !== null ? (
          <span className="tabular-nums text-xs text-slate-700">
            {formatUnitPrice(v)}
          </span>
        ) : null,
    },
    {
      title: <div className="text-right">{increaseLabel}</div>,
      dataIndex: 'increaseAmount',
      key: 'increaseAmount',
      width: 120,
      align: 'right',
      render: (v: number | null) => {
        if (v === null) return null;
        return (
          <span
            className={`tabular-nums text-xs font-medium ${
              v < 0 ? 'text-amber-700' : 'text-slate-900'
            }`}
          >
            {formatVnd(v)}
          </span>
        );
      },
    },
    {
      title: <div className="text-right">{decreaseLabel}</div>,
      dataIndex: 'decreaseAmount',
      key: 'decreaseAmount',
      width: 120,
      align: 'right',
      render: (v: number | null) => {
        if (v === null) return null;
        return (
          <span
            className={`tabular-nums text-xs font-medium ${
              v < 0 ? 'text-amber-700' : 'text-emerald-700'
            }`}
          >
            {formatVnd(v)}
          </span>
        );
      },
    },
    {
      title: <div className="text-right">Số dư lũy kế</div>,
      dataIndex: 'runningBalance',
      key: 'runningBalance',
      width: 125,
      align: 'right',
      render: (v: number | null) => {
        if (v === null) return null;
        return (
          <span
            className={`tabular-nums text-xs font-bold ${
              v > 0 ? 'text-slate-900' : 'text-emerald-700'
            }`}
          >
            {formatVnd(v)}
          </span>
        );
      },
    },
    {
      title: 'Ghi chú',
      dataIndex: 'notes',
      key: 'notes',
      width: 150,
      render: (v: string | null) =>
        v ? <span className="text-xs text-slate-600">{v}</span> : null,
    },
  ];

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
        width="min(1180px, 96vw)"
        extra={
          selectedPartnerRow && (
            <Space size={10}>
              <Space size={6} className="text-xs text-slate-600">
                <span>Chi tiết hàng hóa</span>
                <Switch
                  size="small"
                  checked={showInvoiceItems}
                  onChange={setShowInvoiceItems}
                />
              </Space>
              <Button
                size="small"
                type="primary"
                icon={<DollarOutlined />}
                onClick={() => void handleOpenSettlementFromDrawer()}
              >
                {effectiveDebtType === 'Receivable' ? 'Thu nợ' : 'Trả nợ'}
              </Button>
              <Button
                size="small"
                icon={<DownloadOutlined />}
                onClick={() =>
                  void apiEndpoints.exportPartnerLedgerExcel(selectedPartnerRow.partnerId, {
                    debtType: effectiveDebtType,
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
                <div className="text-slate-500">{increaseLabel}</div>
                <div className="font-bold text-amber-700 tabular-nums mt-0.5">
                  +{formatVnd(ledger.periodIncrease)}
                </div>
              </div>
              <div>
                <div className="text-slate-500">{decreaseLabel}</div>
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

            {showInvoiceItems ? (
              <Table<LedgerDisplayRow>
                size="small"
                bordered
                rowKey="rowKey"
                pagination={false}
                scroll={{ x: 1240 }}
                dataSource={ledgerDisplayRows}
                columns={detailedLedgerColumns}
                locale={{ emptyText: 'Không có chứng từ phát sinh trong khoảng thời gian đã chọn.' }}
                className="border border-slate-300 rounded findesk-debt-detail-table"
                onRow={(row) => {
                  const isAltGroup = row.groupIndex >= 0 && row.groupIndex % 2 === 1;
                  return {
                    className: [
                      row.kind === 'opening' ? 'fd-group-opening' : '',
                      isAltGroup ? 'fd-group-alt' : '',
                      row.isFirstInGroup ? 'fd-group-first' : '',
                      row.isLastInGroup ? 'fd-group-last' : '',
                    ]
                      .filter(Boolean)
                      .join(' '),
                  };
                }}
                summary={() => (
                  <Table.Summary.Row className="bg-blue-50 font-bold">
                    <Table.Summary.Cell index={0} colSpan={8} align="right">
                      <span className="text-xs text-slate-800">CỘNG PHÁT SINH & SỐ DƯ CUỐI KỲ</span>
                    </Table.Summary.Cell>
                    <Table.Summary.Cell index={8} align="right">
                      <span className="tabular-nums text-xs text-slate-900">
                        {formatVnd(ledger.periodIncrease)}
                      </span>
                    </Table.Summary.Cell>
                    <Table.Summary.Cell index={9} align="right">
                      <span className="tabular-nums text-xs text-emerald-700">
                        {formatVnd(ledger.periodDecrease)}
                      </span>
                    </Table.Summary.Cell>
                    <Table.Summary.Cell index={10} align="right">
                      <span className="tabular-nums text-xs text-[#0070F4]">
                        {formatVnd(ledger.closingDebt)}
                      </span>
                    </Table.Summary.Cell>
                    <Table.Summary.Cell index={11} />
                  </Table.Summary.Row>
                )}
              />
            ) : (
              <Table<DebtLedgerEntryDto>
                size="small"
                rowKey="id"
                pagination={{ pageSize: 50, size: 'small' }}
                dataSource={ledger.entries}
                columns={ledgerColumns}
                locale={{ emptyText: 'Không có chứng từ phát sinh trong khoảng thời gian đã chọn.' }}
                className="border border-slate-200 rounded findesk-compact-table"
              />
            )}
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
