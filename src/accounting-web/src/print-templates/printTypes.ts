import type { SalesInvoiceDetailDto } from '../types/api';

export type PaperSize = 'A4' | 'A5' | 'A5Landscape' | 'K80';

export type PrintTemplateKind = 'delivery' | 'invoice';

export interface PrintCompanyInfo {
  name: string;
  address: string;
  phone: string;
  bankBin: string;
  bankName: string;
  bankAccount: string;
  bankAccountName: string;
  invoiceFooterNote: string;
  deliveryFooterNote: string;
}

/**
 * Dữ liệu sạch dành riêng cho Phiếu Giao Hàng (Mẫu 1).
 * Ràng buộc kiểu dữ liệu loại bỏ triệt để mọi trường giá tiền, chiết khấu và công nợ.
 */
export interface DeliveryNoteItemData {
  lineNumber: number;
  productSku: string;
  productName: string;
  unitName: string;
  quantity: number;
  specification: string | null;
  notes: string | null;
}

export interface DeliveryNotePrintData {
  companyName: string;
  companyAddress: string;
  companyPhone: string;
  footerNote: string;
  code: string;
  invoiceDate: string;
  customerCode: string;
  customerName: string;
  recipientName: string;
  deliveryPhone: string;
  deliveryAddress: string;
  notes: string | null;
  createdBy: string;
  totalQuantity: number;
  items: DeliveryNoteItemData[];
}

export interface SalesInvoicePrintItemData {
  lineNumber: number;
  productSku: string;
  productName: string;
  unitName: string;
  specification: string | null;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
  totalLineAmount: number;
  notes: string | null;
}

export interface SalesInvoicePrintData {
  companyName: string;
  companyAddress: string;
  companyPhone: string;
  bankBin: string;
  bankName: string;
  bankAccount: string;
  bankAccountName: string;
  footerNote: string;
  code: string;
  invoiceDate: string;
  customerCode: string;
  customerName: string;
  customerPhone: string | null;
  recipientName: string | null;
  deliveryPhone: string | null;
  deliveryAddress: string | null;
  subTotal: number;
  discount: number;
  totalAmount: number;
  paidAmount: number;
  oldDebt: number;
  newDebt: number;
  returnCreditAmount?: number;
  isQuotation?: boolean;
  notes: string | null;
  createdBy: string;
  items: SalesInvoicePrintItemData[];
}

/**
 * Chuyển hóa an toàn Hóa đơn sang dữ liệu Phiếu Giao Hàng — tuyệt đối không sao chép bất kỳ trường tài chính nào.
 */
export function toDeliveryNotePrintData(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
): DeliveryNotePrintData {
  const items: DeliveryNoteItemData[] = invoice.items.map((item, idx) => ({
    lineNumber: idx + 1,
    productSku: item.productSku,
    productName: item.productName,
    unitName: item.unitName,
    quantity: item.quantity,
    specification: item.specification,
    notes: item.notes,
  }));

  const totalQuantity = items.reduce((acc, row) => acc + row.quantity, 0);

  return {
    companyName: company.name,
    companyAddress: company.address,
    companyPhone: company.phone,
    footerNote: company.deliveryFooterNote,
    code: invoice.code,
    invoiceDate: invoice.invoiceDate,
    customerCode: invoice.customerCode,
    customerName: invoice.customerName,
    recipientName: invoice.recipientName?.trim() || invoice.customerName,
    deliveryPhone: invoice.deliveryPhone?.trim() || invoice.customerPhone || '—',
    deliveryAddress: invoice.deliveryAddress?.trim() || '—',
    notes: invoice.notes,
    createdBy: invoice.createdBy,
    totalQuantity,
    items,
  };
}

export function toSalesInvoicePrintData(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  options?: { isQuotation?: boolean },
): SalesInvoicePrintData {
  return {
    companyName: company.name,
    companyAddress: company.address,
    companyPhone: company.phone,
    bankBin: company.bankBin,
    bankName: company.bankName,
    bankAccount: company.bankAccount,
    bankAccountName: company.bankAccountName,
    footerNote: company.invoiceFooterNote,
    code: invoice.code,
    invoiceDate: invoice.invoiceDate,
    customerCode: invoice.customerCode,
    customerName: invoice.customerName,
    customerPhone: invoice.customerPhone,
    recipientName: invoice.recipientName,
    deliveryPhone: invoice.deliveryPhone,
    deliveryAddress: invoice.deliveryAddress,
    subTotal: invoice.subTotal,
    discount: invoice.discount,
    totalAmount: invoice.totalAmount,
    paidAmount: invoice.paidAmount,
    oldDebt: invoice.oldDebt,
    newDebt: invoice.newDebt,
    returnCreditAmount: invoice.returnCreditAmount ?? 0,
    isQuotation: options?.isQuotation ?? false,
    notes: invoice.notes,
    createdBy: invoice.createdBy,
    items: invoice.items.map((item, idx) => ({
      lineNumber: idx + 1,
      productSku: item.productSku,
      productName: item.productName,
      unitName: item.unitName,
      specification: item.specification,
      quantity: item.quantity,
      unitPrice: item.unitPrice,
      discountAmount: item.discountAmount,
      totalLineAmount: item.totalLineAmount,
      notes: item.notes,
    })),
  };
}
