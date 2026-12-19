import { useEffect, useMemo, useState } from 'react';
import { Button, Modal, Segmented, Select, message } from 'antd';
import { PrinterOutlined } from '@ant-design/icons';
import { usePrintSettingsStore } from '../stores/usePrintSettingsStore';
import type { SalesInvoiceDetailDto, SystemSettingDto } from '../types/api';
import { dispatchDualPrint, dispatchQuotationPrint, dispatchSinglePrint } from './printDispatcher';
import {
  buildCompanyInfoFromSettings,
  renderDeliveryNoteDocumentHtml,
  renderSalesInvoiceDocumentHtml,
  renderSalesQuotationDocumentHtml,
} from './printRenderer';
import { PAPER_SIZE_OPTIONS } from './printStyles';
import type { PaperSize, PrintTemplateKind } from './printTypes';

export interface DualPrintPreviewModalProps {
  invoice: SalesInvoiceDetailDto | null;
  initialMode?: PrintTemplateKind;
  documentKind?: 'invoice' | 'quotation';
  open: boolean;
  onClose: () => void;
  settings?: SystemSettingDto[];
}

export function DualPrintPreviewModal({
  invoice,
  initialMode = 'invoice',
  documentKind = 'invoice',
  open,
  onClose,
  settings,
}: DualPrintPreviewModalProps) {
  const isQuotation = documentKind === 'quotation';
  const deliveryPaperSize = usePrintSettingsStore((s) => s.deliveryPaperSize);
  const invoicePaperSize = usePrintSettingsStore((s) => s.invoicePaperSize);

  const [templateKind, setTemplateKind] = useState<PrintTemplateKind>(initialMode);
  const [paperSize, setPaperSize] = useState<PaperSize>(
    initialMode === 'delivery' ? deliveryPaperSize : invoicePaperSize,
  );
  const [printing, setPrinting] = useState(false);

  useEffect(() => {
    if (open) {
      const nextMode = isQuotation ? 'invoice' : initialMode;
      setTemplateKind(nextMode);
      setPaperSize(nextMode === 'delivery' ? deliveryPaperSize : invoicePaperSize);
    }
  }, [open, isQuotation, initialMode, deliveryPaperSize, invoicePaperSize]);

  const company = useMemo(() => buildCompanyInfoFromSettings(settings), [settings]);

  const previewHtml = useMemo(() => {
    if (!invoice) {
      return '';
    }
    if (isQuotation) {
      return renderSalesQuotationDocumentHtml(invoice, company, paperSize);
    }
    return templateKind === 'delivery'
      ? renderDeliveryNoteDocumentHtml(invoice, company, paperSize)
      : renderSalesInvoiceDocumentHtml(invoice, company, paperSize);
  }, [invoice, company, isQuotation, templateKind, paperSize]);

  const handlePrintCurrent = async () => {
    if (!invoice) return;
    setPrinting(true);
    try {
      const outcome = isQuotation
        ? await dispatchQuotationPrint(invoice, {
            settings,
            paperSizeOverride: paperSize,
          })
        : await dispatchSinglePrint(invoice, templateKind, {
            settings,
            paperSizeOverride: paperSize,
          });
      if (outcome.success) {
        void message.success(outcome.message);
      } else {
        void message.warning(outcome.message);
      }
    } finally {
      setPrinting(false);
    }
  };

  const handlePrintBoth = async () => {
    if (!invoice) return;
    setPrinting(true);
    try {
      const outcomes = await dispatchDualPrint(invoice, 'both', { settings });
      const allOk = outcomes.every((o) => o.success);
      const summary = outcomes.map((o) => o.message).join(' | ');
      if (allOk) {
        void message.success(summary);
      } else {
        void message.warning(summary);
      }
    } finally {
      setPrinting(false);
    }
  };

  const frameWidth =
    paperSize === 'K80'
      ? '340px'
      : paperSize === 'A5'
        ? '560px'
        : paperSize === 'A5Landscape'
          ? '780px'
          : '810px';

  return (
    <Modal
      title={
        invoice
          ? isQuotation
            ? `Bảng Báo Giá (Trước thanh toán) — ${invoice.code}`
            : templateKind === 'delivery'
              ? `Mẫu 1: Phiếu Giao Hàng (Không giá) — ${invoice.code}`
              : `Mẫu 2: Hóa Đơn Bán Hàng (Đủ giá & VietQR) — ${invoice.code}`
          : 'Xem trước mẫu in'
      }
      open={open}
      onCancel={onClose}
      width={880}
      destroyOnHidden
      footer={[
        <Button key="close" onClick={onClose}>
          Đóng
        </Button>,
        ...(!isQuotation
          ? [
              <Button
                key="print-both"
                loading={printing}
                icon={<PrinterOutlined />}
                onClick={() => void handlePrintBoth()}
              >
                In cả 2 mẫu
              </Button>,
            ]
          : []),
        <Button
          key="print-one"
          type="primary"
          loading={printing}
          icon={<PrinterOutlined />}
          onClick={() => void handlePrintCurrent()}
        >
          {isQuotation
            ? 'In Bảng Báo Giá'
            : templateKind === 'delivery'
              ? 'In Phiếu Giao Hàng'
              : 'In Hóa Đơn Bán Hàng'}
        </Button>,
      ]}
    >
      {invoice && (
        <div className="space-y-3">
          <div className="flex flex-wrap items-center justify-between gap-2 bg-slate-50 border border-slate-200 rounded p-2">
            {isQuotation ? (
              <span className="text-xs font-semibold text-slate-700 px-1">
                Mẫu Bảng Báo Giá (Theo mẫu Hóa Đơn Bán Hàng)
              </span>
            ) : (
              <Segmented
                value={templateKind}
                onChange={(val) => {
                  const next = val as PrintTemplateKind;
                  setTemplateKind(next);
                  setPaperSize(next === 'delivery' ? deliveryPaperSize : invoicePaperSize);
                }}
                options={[
                  { label: 'Mẫu 1: Phiếu Giao Hàng (Ẩn giá)', value: 'delivery' },
                  { label: 'Mẫu 2: Hóa Đơn Bán Hàng (Có giá & QR)', value: 'invoice' },
                ]}
              />
            )}

            <div className="flex items-center gap-2">
              <span className="text-xs font-medium text-slate-600">Khổ giấy:</span>
              <Select<PaperSize>
                size="small"
                style={{ width: 205 }}
                value={paperSize}
                onChange={setPaperSize}
                options={PAPER_SIZE_OPTIONS}
              />
            </div>
          </div>

          <div className="bg-slate-200/80 border border-slate-300 rounded p-4 max-h-[68vh] overflow-auto flex justify-center">
            <iframe
              title={`print-preview-${invoice.code}-${templateKind}`}
              srcDoc={previewHtml}
              style={{ width: frameWidth, minHeight: paperSize === 'K80' ? '440px' : '560px', height: '62vh' }}
              className="bg-white border border-slate-300 shadow-sm rounded-sm"
            />
          </div>
        </div>
      )}
    </Modal>
  );
}
