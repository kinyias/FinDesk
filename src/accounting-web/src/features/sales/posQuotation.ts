import dayjs from 'dayjs';
import {
  computeLineDiscountVnd,
  computeLineTotal,
  computeOrderTotals,
  type PosOrderTab,
} from '../../stores/usePosStore';
import type { PartnerDto, SalesInvoiceDetailDto } from '../../types/api';

/**
 * Chuyển giỏ hàng POS hiện tại thành dữ liệu tạm để in Bảng Báo Giá trước khi thanh toán.
 * Không ghi nhận doanh thu, không trừ tồn kho và không gán số tiền đã trả.
 */
export function buildQuotationInvoiceFromPosTab(
  tab: PosOrderTab,
  options?: {
    fallbackCustomer?: PartnerDto | null;
    createdBy?: string;
    nowIso?: string;
  },
): SalesInvoiceDetailDto {
  const totals = computeOrderTotals(tab);
  const nowIso = options?.nowIso ?? new Date().toISOString();
  const invoiceDate = tab.invoiceDateTouched
    ? tab.invoiceDateIso || nowIso
    : nowIso;
  const fallback = options?.fallbackCustomer;
  const quotationCode =
    tab.draftInvoiceCode?.trim() || `BG-${dayjs(invoiceDate).format('YYMMDD-HHmm')}`;

  return {
    id: tab.draftInvoiceId ?? `quotation-${tab.tabId}`,
    code: quotationCode,
    customerId: tab.customerId ?? fallback?.id ?? '',
    customerCode: tab.customerCode || fallback?.code || 'KH-0000',
    customerName: tab.customerName || fallback?.name || 'Khách lẻ',
    customerPhone: tab.customerPhone ?? fallback?.phone ?? null,
    invoiceDate,
    recipientName: tab.recipientName.trim() || null,
    deliveryPhone: tab.deliveryPhone.trim() || null,
    deliveryAddress: tab.deliveryAddress.trim() || null,
    subTotal: totals.subTotal,
    discount: totals.invoiceDiscount,
    totalAmount: totals.totalAmount,
    paidAmount: 0,
    oldDebt: tab.oldDebt,
    newDebt: tab.oldDebt,
    status: 'Draft',
    notes: tab.notes.trim() || null,
    cancelReason: null,
    cancelledAt: null,
    cancelledBy: null,
    createdAt: nowIso,
    createdBy: options?.createdBy?.trim() || 'Nhân viên',
    items: tab.items.map((line) => ({
      id: line.lineKey,
      productId: line.productId,
      productSku: line.sku,
      productName: line.name,
      unitName: line.unitName,
      specification: line.specification,
      quantity: line.quantity,
      unitPrice: line.unitPrice,
      discountAmount: computeLineDiscountVnd(line),
      totalLineAmount: computeLineTotal(line),
      notes: line.notes.trim() || null,
    })),
    paymentVouchers: [],
  };
}
