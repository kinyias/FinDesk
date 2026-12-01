import { desktopBridge } from '../bridge/desktopBridge';
import { usePrintSettingsStore } from '../stores/usePrintSettingsStore';
import type { SalesInvoiceDetailDto, SystemSettingDto } from '../types/api';
import {
  buildCompanyInfoFromSettings,
  renderDeliveryNoteDocumentHtml,
  renderSalesInvoiceDocumentHtml,
} from './printRenderer';
import type { PaperSize, PrintTemplateKind } from './printTypes';

export interface PrintExecutionOutcome {
  template: PrintTemplateKind;
  success: boolean;
  mode: 'silent' | 'browser';
  printerName: string;
  paperSize: PaperSize;
  message: string;
}

function printHtmlViaBrowserIframe(html: string): Promise<void> {
  return new Promise((resolve) => {
    if (typeof document === 'undefined') {
      resolve();
      return;
    }

    const iframe = document.createElement('iframe');
    iframe.style.position = 'fixed';
    iframe.style.right = '0';
    iframe.style.bottom = '0';
    iframe.style.width = '0';
    iframe.style.height = '0';
    iframe.style.border = '0';
    iframe.setAttribute('aria-hidden', 'true');
    iframe.srcdoc = html;

    let finished = false;
    const cleanup = () => {
      if (finished) {
        return;
      }
      finished = true;
      window.setTimeout(() => {
        iframe.remove();
      }, 300);
      resolve();
    };

    iframe.onload = () => {
      try {
        const win = iframe.contentWindow;
        if (!win) {
          cleanup();
          return;
        }
        win.onafterprint = cleanup;
        win.focus();
        win.print();
        window.setTimeout(cleanup, 1500);
      } catch {
        window.print();
        cleanup();
      }
    };

    document.body.appendChild(iframe);
  });
}

export async function dispatchSinglePrint(
  invoice: SalesInvoiceDetailDto,
  template: PrintTemplateKind,
  options?: {
    settings?: SystemSettingDto[];
    paperSizeOverride?: PaperSize;
  },
): Promise<PrintExecutionOutcome> {
  const printPrefs = usePrintSettingsStore.getState();
  const company = buildCompanyInfoFromSettings(options?.settings);

  const paperSize =
    options?.paperSizeOverride ??
    (template === 'delivery' ? printPrefs.deliveryPaperSize : printPrefs.invoicePaperSize);

  const html =
    template === 'delivery'
      ? renderDeliveryNoteDocumentHtml(invoice, company, paperSize)
      : renderSalesInvoiceDocumentHtml(invoice, company, paperSize);

  if (desktopBridge.isDesktopShell()) {
    const res = await desktopBridge.silentPrint(template, html, paperSize);
    return {
      template,
      success: res.success,
      mode: 'silent',
      printerName: res.printerName,
      paperSize,
      message: res.message,
    };
  }

  await printHtmlViaBrowserIframe(html);
  return {
    template,
    success: true,
    mode: 'browser',
    printerName: 'Hộp thoại in trình duyệt',
    paperSize,
    message: `Đã mở hộp thoại in trình duyệt (${paperSize}).`,
  };
}

export async function dispatchDualPrint(
  invoice: SalesInvoiceDetailDto,
  mode: 'delivery' | 'invoice' | 'both',
  options?: {
    settings?: SystemSettingDto[];
  },
): Promise<PrintExecutionOutcome[]> {
  const outcomes: PrintExecutionOutcome[] = [];

  if (mode === 'delivery' || mode === 'both') {
    outcomes.push(
      await dispatchSinglePrint(invoice, 'delivery', { settings: options?.settings }),
    );
  }

  if (mode === 'invoice' || mode === 'both') {
    outcomes.push(
      await dispatchSinglePrint(invoice, 'invoice', { settings: options?.settings }),
    );
  }

  return outcomes;
}
