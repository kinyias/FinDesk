import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Checkbox,
  DatePicker,
  Input,
  Modal,
  Radio,
  Spin,
  Switch,
  Table,
  Tag,
  message,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { ThunderboltOutlined } from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import type {
  CashVoucherInvoiceAllocationInput,
  DebtType,
  OpenDebtInvoiceDto,
  PartnerDto,
  PaymentMethod,
} from '../../types/api';
import { formatDateTime, formatVnd, roundMoney } from '../../utils/formatters';

export interface DebtSettlementModalProps {
  partner: PartnerDto | null;
  initialDebtType?: DebtType;
  open: boolean;
  onClose: () => void;
  onSuccess?: () => void;
}

interface EditableAllocationRow extends OpenDebtInvoiceDto {
  selected: boolean;
  allocatedAmount: number;
}

export function DebtSettlementModal({
  partner,
  initialDebtType = 'Receivable',
  open,
  onClose,
  onSuccess,
}: DebtSettlementModalProps) {
  const queryClient = useQueryClient();

  const [debtType, setDebtType] = useState<DebtType>(initialDebtType);
  const [amount, setAmount] = useState<number>(0);
  const [paymentMethod, setPaymentMethod] = useState<PaymentMethod>('Cash');
  const [voucherDate, setVoucherDate] = useState<Dayjs>(dayjs());
  const [description, setDescription] = useState<string>('');
  const [autoFifo, setAutoFifo] = useState<boolean>(true);
  const [rows, setRows] = useState<EditableAllocationRow[]>([]);

  useEffect(() => {
    if (!open || !partner) return;
    const defaultType =
      partner.partnerType === 'Supplier'
        ? 'Payable'
        : partner.partnerType === 'Customer'
          ? 'Receivable'
          : initialDebtType;
    setDebtType(defaultType);
    const defaultDebt =
      defaultType === 'Receivable' ? partner.currentReceivable : (partner.currentPayable ?? 0);
    setAmount(Math.max(0, roundMoney(defaultDebt)));
    setPaymentMethod('Cash');
    setVoucherDate(dayjs());
    setDescription(
      defaultType === 'Receivable'
        ? `Thu nợ khách hàng ${partner.name}`
        : `Trả nợ nhà cung cấp ${partner.name}`,
    );
    setAutoFifo(true);
  }, [open, partner, initialDebtType]);

  const openInvoicesQuery = useQuery({
    queryKey: ['open-debt-invoices', partner?.id, debtType],
    queryFn: () => apiEndpoints.getPartnerOpenInvoices(partner!.id, debtType),
    enabled: Boolean(open && partner?.id),
  });

  const applyFifoDistribution = (
    invoices: OpenDebtInvoiceDto[],
    totalAmount: number,
  ): EditableAllocationRow[] => {
    let remainingBudget = Math.max(0, roundMoney(totalAmount));
    return invoices.map((inv) => {
      const take = roundMoney(Math.min(remainingBudget, Math.max(0, inv.remainingAmount)));
      remainingBudget = Math.max(0, roundMoney(remainingBudget - take));
      return {
        ...inv,
        selected: take > 0,
        allocatedAmount: take,
      };
    });
  };

  useEffect(() => {
    const invoices = openInvoicesQuery.data?.openInvoices ?? [];
    if (autoFifo) {
      setRows(applyFifoDistribution(invoices, amount));
    } else {
      setRows((prev) => {
        const prevMap = new Map(prev.map((r) => [r.invoiceId, r]));
        return invoices.map((inv) => {
          const old = prevMap.get(inv.invoiceId);
          return old ?? { ...inv, selected: false, allocatedAmount: 0 };
        });
      });
    }
  }, [openInvoicesQuery.data, autoFifo, amount]);

  const totalAllocated = useMemo(
    () => roundMoney(rows.reduce((acc, r) => acc + (r.selected ? r.allocatedAmount : 0), 0)),
    [rows],
  );

  const settleMutation = useMutation({
    mutationFn: async () => {
      if (!partner) throw new Error('Chưa chọn đối tác.');
      const allocations: CashVoucherInvoiceAllocationInput[] = rows
        .filter((r) => r.selected && r.allocatedAmount > 0)
        .map((r) => ({ invoiceId: r.invoiceId, allocatedAmount: r.allocatedAmount }));

      return apiEndpoints.createCashVoucher({
        voucherType: debtType === 'Receivable' ? 'Receipt' : 'Payment',
        category: debtType === 'Receivable' ? 'CustomerDebtCollection' : 'SupplierDebtPayment',
        partnerId: partner.id,
        amount,
        paymentMethod,
        voucherDate: voucherDate.toISOString(),
        description: description.trim() || null,
        autoAllocateFifo: false,
        invoiceAllocations: allocations.length > 0 ? allocations : null,
      });
    },
    onSuccess: (created) => {
      void message.success(
        `Đã lập ${created.voucherTypeLabel} ${created.code} (${formatVnd(created.amount)}).`,
      );
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
      void queryClient.invalidateQueries({ queryKey: ['partners'] });
      void queryClient.invalidateQueries({ queryKey: ['sales-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['purchase-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['open-debt-invoices'] });
      void queryClient.invalidateQueries({ queryKey: ['debt-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['partner-debt-ledger'] });
      void queryClient.invalidateQueries({ queryKey: ['dashboard-overview'] });
      onSuccess?.();
      onClose();
    },
    onError: (err) => {
      void message.error(getApiErrorMessage(err, 'Không thể lập chứng từ thanh toán công nợ.'));
    },
  });

  const computeNextAmount = (
    prevRows: EditableAllocationRow[],
    nextRows: EditableAllocationRow[],
    currentAmount: number,
  ) => {
    const prevSum = roundMoney(
      prevRows.reduce((acc, x) => acc + (x.selected ? x.allocatedAmount : 0), 0),
    );
    const nextSum = roundMoney(
      nextRows.reduce((acc, x) => acc + (x.selected ? x.allocatedAmount : 0), 0),
    );
    if (currentAmount > prevSum) {
      return nextSum > currentAmount ? nextSum : currentAmount;
    }
    return nextSum;
  };

  const handleToggleInvoice = (invoiceId: string, checked: boolean) => {
    setAutoFifo(false);
    const next = rows.map((r) => {
      if (r.invoiceId !== invoiceId) return r;
      const allocated = checked ? r.remainingAmount : 0;
      return { ...r, selected: checked, allocatedAmount: allocated };
    });
    setRows(next);
    setAmount(computeNextAmount(rows, next, amount));
  };

  const handleEditAllocated = (invoiceId: string, val: number) => {
    setAutoFifo(false);
    const next = rows.map((r) => {
      if (r.invoiceId !== invoiceId) return r;
      const clamped = Math.max(0, Math.min(r.remainingAmount, roundMoney(val)));
      return { ...r, selected: clamped > 0, allocatedAmount: clamped };
    });
    setRows(next);
    setAmount(computeNextAmount(rows, next, amount));
  };

  const currentDebt =
    openInvoicesQuery.data?.currentPartnerDebt ??
    (partner
      ? debtType === 'Receivable'
        ? partner.currentReceivable
        : (partner.currentPayable ?? 0)
      : 0);

  const columns: ColumnsType<EditableAllocationRow> = [
    {
      title: 'Chọn',
      key: 'select',
      width: 55,
      align: 'center',
      render: (_: unknown, r) => (
        <Checkbox
          checked={r.selected}
          onChange={(e) => handleToggleInvoice(r.invoiceId, e.target.checked)}
        />
      ),
    },
    {
      title: 'Mã chứng từ',
      dataIndex: 'code',
      key: 'code',
      width: 145,
      render: (code: string, r) => (
        <div>
          <span className="font-semibold text-[#0070F4]">{code}</span>
          <div className="text-[11px] text-slate-500 tabular-nums">
            {formatDateTime(r.invoiceDate)}
          </div>
        </div>
      ),
    },
    {
      title: <div className="text-right">Tổng tiền</div>,
      dataIndex: 'totalAmount',
      key: 'totalAmount',
      width: 115,
      align: 'right',
      render: (v: number) => <span className="tabular-nums text-slate-600">{formatVnd(v)}</span>,
    },
    {
      title: <div className="text-right">Còn nợ</div>,
      dataIndex: 'remainingAmount',
      key: 'remainingAmount',
      width: 135,
      align: 'right',
      render: (v: number, r) => (
        <div className="text-right">
          <span className="tabular-nums font-semibold text-amber-700">{formatVnd(v)}</span>
          {(r.returnCreditAmount ?? 0) > 0 && (
            <div className="text-[11px] text-slate-500 tabular-nums">
              Trừ trả hàng: {formatVnd(r.returnCreditAmount!)}
            </div>
          )}
        </div>
      ),
    },
    {
      title: <div className="text-right">Phân bổ trả</div>,
      key: 'allocatedAmount',
      width: 155,
      align: 'right',
      render: (_: unknown, r) => (
        <CurrencyInput
          size="small"
          allowDecimal
          min={0}
          max={r.remainingAmount}
          value={r.allocatedAmount}
          onChange={(val) => handleEditAllocated(r.invoiceId, val ?? 0)}
        />
      ),
    },
  ];

  const unallocatedAmount = Math.max(0, roundMoney(amount - totalAllocated));

  return (
    <Modal
      title={
        partner
          ? `${debtType === 'Receivable' ? 'Thu nợ Khách hàng' : 'Trả nợ Nhà cung cấp'}: ${
              partner.code
            } — ${partner.name}`
          : 'Thanh toán công nợ'
      }
      open={open}
      onCancel={onClose}
      width={760}
      destroyOnHidden
      okText={debtType === 'Receivable' ? 'Xác nhận Thu nợ' : 'Xác nhận Trả nợ'}
      cancelText="Đóng"
      confirmLoading={settleMutation.isPending}
      okButtonProps={{ disabled: amount <= 0 || totalAllocated > amount }}
      onOk={() => settleMutation.mutate()}
    >
      {partner && (
        <div className="space-y-3 pt-1">
          {partner.partnerType === 'Both' && (
            <div className="flex items-center justify-between bg-slate-50 border border-slate-200 rounded p-2 text-xs">
              <span className="font-semibold text-slate-700">Loại công nợ xử lý:</span>
              <Radio.Group
                size="small"
                value={debtType}
                onChange={(e) => {
                  const next = e.target.value as DebtType;
                  setDebtType(next);
                  const d =
                    next === 'Receivable' ? partner.currentReceivable : (partner.currentPayable ?? 0);
                  setAmount(Math.max(0, roundMoney(d)));
                  const defaultReceivableDesc = `Thu nợ khách hàng ${partner.name}`;
                  const defaultPayableDesc = `Trả nợ nhà cung cấp ${partner.name}`;
                  setDescription((prev) => {
                    const trimmed = prev.trim();
                    if (!trimmed || trimmed === defaultReceivableDesc || trimmed === defaultPayableDesc) {
                      return next === 'Receivable' ? defaultReceivableDesc : defaultPayableDesc;
                    }
                    return prev;
                  });
                  setAutoFifo(true);
                }}
              >
                <Radio value="Receivable">Thu nợ Phải thu</Radio>
                <Radio value="Payable">Trả nợ Phải trả</Radio>
              </Radio.Group>
            </div>
          )}

          <div className="grid grid-cols-1 sm:grid-cols-3 gap-2.5 bg-slate-50 border border-slate-200 rounded p-3 text-xs">
            <div>
              <div className="text-slate-500">
                {debtType === 'Receivable' ? 'Nợ phải thu hiện tại' : 'Nợ phải trả NCC hiện tại'}
              </div>
              <div
                className={`text-base font-bold tabular-nums mt-0.5 ${
                  currentDebt > 0 ? 'text-red-600' : 'text-emerald-700'
                }`}
              >
                {formatVnd(currentDebt)}
              </div>
            </div>
            <div>
              <div className="text-slate-500">Số tiền thanh toán kỳ này</div>
              <CurrencyInput
                size="small"
                allowDecimal
                className="mt-0.5"
                min={0}
                value={amount}
                onChange={(val) => setAmount(val ?? 0)}
              />
            </div>
            <div className="flex flex-col justify-between items-end">
              <Button
                size="small"
                type="link"
                className="px-0 h-auto"
                onClick={() => {
                  setAmount(Math.max(0, roundMoney(currentDebt)));
                  setAutoFifo(true);
                }}
              >
                Thanh toán 100% nợ hiện tại
              </Button>
              {(() => {
                const remainingAfter = roundMoney(currentDebt - amount);
                return (
                  <div className="text-[11px] text-slate-500">
                    Còn lại sau TT:{' '}
                    <strong
                      className={`tabular-nums ${remainingAfter < 0 ? 'text-amber-600' : 'text-slate-800'}`}
                    >
                      {formatVnd(remainingAfter)}
                    </strong>
                    {remainingAfter < 0 && (
                      <span className="ml-1 text-amber-600">(vượt nợ hiện tại)</span>
                    )}
                  </div>
                );
              })()}
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-3 gap-2.5 text-xs">
            <div>
              <div className="font-semibold text-slate-700 mb-1">Phương thức</div>
              <Radio.Group
                size="small"
                value={paymentMethod}
                onChange={(e) => setPaymentMethod(e.target.value as PaymentMethod)}
              >
                <Radio value="Cash">Tiền mặt</Radio>
                <Radio value="BankTransfer">Chuyển khoản</Radio>
              </Radio.Group>
            </div>
            <div>
              <div className="font-semibold text-slate-700 mb-1">Ngày chứng từ</div>
              <DatePicker
                showTime
                size="small"
                className="w-full"
                format="DD/MM/YYYY HH:mm"
                allowClear={false}
                value={voucherDate}
                onChange={(val) => setVoucherDate(val ?? dayjs())}
              />
            </div>
            <div>
              <div className="font-semibold text-slate-700 mb-1">Diễn giải</div>
              <Input
                size="small"
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                placeholder="Ghi chú thu/chi công nợ..."
              />
            </div>
          </div>

          <div className="flex flex-wrap items-center justify-between gap-2 pt-1 border-t border-slate-200">
            <div className="flex items-center gap-2 text-xs">
              <Switch size="small" checked={autoFifo} onChange={setAutoFifo} />
              <span className="font-medium text-slate-800 inline-flex items-center gap-1">
                <ThunderboltOutlined className="text-[#0070F4]" />
                Tự động phân bổ theo thứ tự hóa đơn cũ nhất (FIFO)
              </span>
            </div>
            <Tag color="blue" className="m-0 tabular-nums text-xs">
              Đã gắn hóa đơn: {formatVnd(totalAllocated)}
            </Tag>
          </div>

          {openInvoicesQuery.isLoading ? (
            <div className="py-6 flex items-center justify-center gap-2 text-xs text-slate-500">
              <Spin size="small" />
              <span>Đang tải các hóa đơn còn nợ...</span>
            </div>
          ) : (
            <Table<EditableAllocationRow>
              size="small"
              rowKey="invoiceId"
              pagination={false}
              scroll={{ y: 240 }}
              dataSource={rows}
              columns={columns}
              locale={{
                emptyText:
                  'Không có hóa đơn chưa trả hết. Số tiền sẽ ghi giảm trực tiếp vào công nợ chung / nợ đầu kỳ của đối tác.',
              }}
              className="border border-slate-200 rounded"
            />
          )}

          {unallocatedAmount > 0 && (
            <Alert
              type="info"
              showIcon
              className="text-xs"
              message={`Khoản chênh lệch ${formatVnd(
                unallocatedAmount,
              )} chưa gắn hóa đơn sẽ tự động cấn trừ trực tiếp vào công nợ chung / công nợ đầu kỳ của ${partner.name}.`}
            />
          )}
        </div>
      )}
    </Modal>
  );
}
