import { renderToStaticMarkup } from 'react-dom/server';
import type { SalesInvoiceDetailDto, SystemSettingDto } from '../types/api';
import { DeliveryNoteTemplate } from './DeliveryNoteTemplate';
import { wrapStandalonePrintHtml } from './printStyles';
import {
  toDeliveryNotePrintData,
  toSalesInvoicePrintData,
  type PaperSize,
  type PrintCompanyInfo,
} from './printTypes';
import { SalesInvoiceTemplate } from './SalesInvoiceTemplate';

export function buildCompanyInfoFromSettings(settings?: SystemSettingDto[]): PrintCompanyInfo {
  const map = new Map<string, string>();
  for (const row of settings ?? []) {
    map.set(row.key.toLowerCase(), row.value ?? '');
  }

  return {
    name: map.get('company.name')?.trim() || 'Cửa hàng / Doanh nghiệp',
    address: map.get('company.address')?.trim() || '',
    phone: map.get('company.phone')?.trim() || '',
    bankBin: map.get('company.bankbin')?.trim() || '',
    bankName: map.get('company.bankname')?.trim() || '',
    bankAccount: map.get('company.bankaccount')?.trim() || '',
    bankAccountName: map.get('company.bankaccountname')?.trim() || '',
    invoiceFooterNote:
      map.get('invoice.footernote')?.trim() || 'Cảm ơn Quý khách đã tin tưởng và ủng hộ!',
    deliveryFooterNote:
      map.get('delivery.footernote')?.trim() ||
      'Vui lòng kiểm tra đủ số lượng và quy cách trước khi ký nhận.',
  };
}

export function renderDeliveryNoteMarkup(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize,
): string {
  const cleanData = toDeliveryNotePrintData(invoice, company);
  return renderToStaticMarkup(<DeliveryNoteTemplate data={cleanData} paperSize={paperSize} />);
}

export function renderSalesInvoiceMarkup(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize,
): string {
  const invoiceData = toSalesInvoicePrintData(invoice, company);
  return renderToStaticMarkup(<SalesInvoiceTemplate data={invoiceData} paperSize={paperSize} />);
}

export function renderSalesQuotationMarkup(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize,
): string {
  const quotationData = toSalesInvoicePrintData(invoice, company, { isQuotation: true });
  return renderToStaticMarkup(<SalesInvoiceTemplate data={quotationData} paperSize={paperSize} />);
}

export function renderDeliveryNoteDocumentHtml(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize,
): string {
  const markup = renderDeliveryNoteMarkup(invoice, company, paperSize);
  return wrapStandalonePrintHtml(`Phieu Giao Hang - ${invoice.code}`, markup, paperSize);
}

export function renderSalesInvoiceDocumentHtml(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize,
): string {
  const markup = renderSalesInvoiceMarkup(invoice, company, paperSize);
  return wrapStandalonePrintHtml(`Hoa Don Ban Hang - ${invoice.code}`, markup, paperSize);
}

export function renderSalesQuotationDocumentHtml(
  invoice: SalesInvoiceDetailDto,
  company: PrintCompanyInfo,
  paperSize: PaperSize,
): string {
  const markup = renderSalesQuotationMarkup(invoice, company, paperSize);
  return wrapStandalonePrintHtml(`Bang Bao Gia - ${invoice.code}`, markup, paperSize);
}
