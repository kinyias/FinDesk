import { desktopBridge } from '../bridge/desktopBridge';
import { usePrintSettingsStore } from '../stores/usePrintSettingsStore';
import type { SalesInvoiceDetailDto, SystemSettingDto } from '../types/api';
import {
  buildCompanyInfoFromSettings,
  renderDeliveryNoteMarkup,
  renderSalesInvoiceMarkup,
  renderSalesQuotationMarkup,
} from './printRenderer';
import { buildPrintPageCss, wrapStandalonePrintHtml } from './printStyles';
import type { PaperSize, PrintTemplateKind } from './printTypes';

export interface PrintExecutionOutcome {
  template: PrintTemplateKind;
  success: boolean;
  mode: 'silent' | 'browser';
  printerName: string;
  paperSize: PaperSize;
  message: string;
}

export interface PrintDispatchOptions {
  settings?: SystemSettingDto[];
  paperSizeOverride?: PaperSize;
  forcePreview?: boolean;
}

export interface PrintableDocumentPayload {
  template: PrintTemplateKind;
  title: string;
  markupHtml: string;
  standaloneHtml: string;
  paperSize: PaperSize;
}

const PRINT_ROOT_ID = 'findesk-print-root';
const PRINT_STYLE_ID = 'findesk-print-style';
const PRINTING_BODY_CLASS = 'findesk-printing';

let activePrintCleanup: (() => void) | null = null;

export function cleanupActivePrintSession(): void {
  if (activePrintCleanup) {
    activePrintCleanup();
  }
}

function waitMs(ms: number): Promise<void> {
  return new Promise((resolve) => {
    window.setTimeout(resolve, ms);
  });
}

async function waitForNextPaint(): Promise<void> {
  if (typeof window === 'undefined' || typeof window.requestAnimationFrame !== 'function') {
    return;
  }
  await new Promise<void>((resolve) => {
    window.requestAnimationFrame(() => {
      window.requestAnimationFrame(() => resolve());
    });
  });
}

async function printDocumentViaPreview(
  markupHtml: string,
  paperSize: PaperSize,
  documentTitle: string,
): Promise<void> {
  if (typeof document === 'undefined' || typeof window === 'undefined') {
    return;
  }

  cleanupActivePrintSession();

  const previousTitle = document.title;
  const safeTitle = documentTitle.replace(/[<>&"]/g, '');

  const styleEl = document.createElement('style');
  styleEl.id = PRINT_STYLE_ID;
  styleEl.textContent = buildPrintPageCss(paperSize, { scopeSelector: `#${PRINT_ROOT_ID}` });

  const rootEl = document.createElement('div');
  rootEl.id = PRINT_ROOT_ID;
  rootEl.setAttribute('aria-hidden', 'true');
  rootEl.innerHTML = markupHtml;

  document.head.appendChild(styleEl);
  document.body.appendChild(rootEl);
  document.body.classList.add(PRINTING_BODY_CLASS);
  if (safeTitle) {
    document.title = safeTitle;
  }

  const fontReadyPromise =
    document.fonts?.ready !== undefined
      ? Promise.race([document.fonts.ready.then(() => undefined), waitMs(120)])
      : Promise.resolve();
  await fontReadyPromise;
  await waitForNextPaint();

  await new Promise<void>((resolve) => {
    let cleanedUp = false;
    let sawPrintMediaTrue = false;
    let interactionTimer: number | undefined;
    let postReturnTimer: number | undefined;

    const mediaQueryList =
      typeof window.matchMedia === 'function' ? window.matchMedia('print') : null;

    const onMediaChange = (event: MediaQueryListEvent) => {
      if (event.matches) {
        sawPrintMediaTrue = true;
        return;
      }
      if (sawPrintMediaTrue) {
        cleanup();
      }
    };

    const onAfterPrint = () => {
      cleanup();
    };

    const onUserInteraction = () => {
      cleanup();
    };

    const cleanup = () => {
      if (cleanedUp) {
        return;
      }
      cleanedUp = true;
      if (interactionTimer !== undefined) {
        window.clearTimeout(interactionTimer);
      }
      if (postReturnTimer !== undefined) {
        window.clearTimeout(postReturnTimer);
      }
      window.removeEventListener('afterprint', onAfterPrint);
      window.removeEventListener('pagehide', onAfterPrint);
      window.removeEventListener('pointerdown', onUserInteraction, true);
      window.removeEventListener('keydown', onUserInteraction, true);
      mediaQueryList?.removeEventListener?.('change', onMediaChange);

      styleEl.remove();
      rootEl.remove();
      document.body.classList.remove(PRINTING_BODY_CLASS);
      document.title = previousTitle;
      if (activePrintCleanup === cleanup) {
        activePrintCleanup = null;
      }
      resolve();
    };

    activePrintCleanup = cleanup;

    window.addEventListener('afterprint', onAfterPrint);
    window.addEventListener('pagehide', onAfterPrint);
    mediaQueryList?.addEventListener?.('change', onMediaChange);

    interactionTimer = window.setTimeout(() => {
      if (!cleanedUp) {
        window.addEventListener('pointerdown', onUserInteraction, { capture: true, once: true });
        window.addEventListener('keydown', onUserInteraction, { capture: true, once: true });
      }
    }, 500);

    const triggerFallbackWindowPrint = () => {
      try {
        window.print();
      } finally {
        postReturnTimer = window.setTimeout(() => {
          if (!cleanedUp && mediaQueryList?.matches !== true) {
            cleanup();
          }
        }, 200);
      }
    };

    if (desktopBridge.isDesktopShell()) {
      void desktopBridge
        .showPrintPreview()
        .then((res) => {
          if (!res?.ok && !cleanedUp) {
            triggerFallbackWindowPrint();
          }
        })
        .catch(() => {
          if (!cleanedUp) {
            triggerFallbackWindowPrint();
          }
        });
      return;
    }

    triggerFallbackWindowPrint();
  });
}

export async function dispatchHtmlPrint(
  payload: PrintableDocumentPayload,
  options?: { forcePreview?: boolean },
): Promise<PrintExecutionOutcome> {
  const printPrefs = usePrintSettingsStore.getState();
  const shouldUseSilentPrint =
    desktopBridge.isDesktopShell() &&
    printPrefs.silentPrint &&
    !options?.forcePreview;

  if (shouldUseSilentPrint) {
    const res = await desktopBridge.silentPrint(
      payload.template,
      payload.standaloneHtml,
      payload.paperSize,
    );
    return {
      template: payload.template,
      success: res.success,
      mode: 'silent',
      printerName: res.printerName,
      paperSize: payload.paperSize,
      message: res.message,
    };
  }

  await printDocumentViaPreview(payload.markupHtml, payload.paperSize, payload.title);
  return {
    template: payload.template,
    success: true,
    mode: 'browser',
    printerName: 'Hộp thoại xem trước khi in',
    paperSize: payload.paperSize,
    message: `Đã mở hộp thoại xem trước (${payload.paperSize}).`,
  };
}

export async function dispatchSinglePrint(
  invoice: SalesInvoiceDetailDto,
  template: PrintTemplateKind,
  options?: PrintDispatchOptions,
): Promise<PrintExecutionOutcome> {
  const printPrefs = usePrintSettingsStore.getState();
  const company = buildCompanyInfoFromSettings(options?.settings);

  const paperSize =
    options?.paperSizeOverride ??
    (template === 'delivery' ? printPrefs.deliveryPaperSize : printPrefs.invoicePaperSize);

  const title =
    template === 'delivery'
      ? `Phieu Giao Hang - ${invoice.code}`
      : `Hoa Don Ban Hang - ${invoice.code}`;
  const markupHtml =
    template === 'delivery'
      ? renderDeliveryNoteMarkup(invoice, company, paperSize)
      : renderSalesInvoiceMarkup(invoice, company, paperSize);
  const standaloneHtml = wrapStandalonePrintHtml(title, markupHtml, paperSize);

  return dispatchHtmlPrint(
    {
      template,
      title,
      markupHtml,
      standaloneHtml,
      paperSize,
    },
    { forcePreview: options?.forcePreview },
  );
}

export async function dispatchQuotationPrint(
  invoice: SalesInvoiceDetailDto,
  options?: PrintDispatchOptions,
): Promise<PrintExecutionOutcome> {
  const printPrefs = usePrintSettingsStore.getState();
  const company = buildCompanyInfoFromSettings(options?.settings);

  const paperSize = options?.paperSizeOverride ?? printPrefs.invoicePaperSize;
  const title = `Bang Bao Gia - ${invoice.code}`;
  const markupHtml = renderSalesQuotationMarkup(invoice, company, paperSize);
  const standaloneHtml = wrapStandalonePrintHtml(title, markupHtml, paperSize);

  return dispatchHtmlPrint(
    {
      template: 'invoice',
      title,
      markupHtml,
      standaloneHtml,
      paperSize,
    },
    { forcePreview: options?.forcePreview },
  );
}

export async function dispatchDualPrint(
  invoice: SalesInvoiceDetailDto,
  mode: 'delivery' | 'invoice' | 'both',
  options?: PrintDispatchOptions,
): Promise<PrintExecutionOutcome[]> {
  const outcomes: PrintExecutionOutcome[] = [];

  if (mode === 'delivery' || mode === 'both') {
    outcomes.push(
      await dispatchSinglePrint(invoice, 'delivery', {
        settings: options?.settings,
        forcePreview: options?.forcePreview,
      }),
    );
  }

  if (mode === 'invoice' || mode === 'both') {
    outcomes.push(
      await dispatchSinglePrint(invoice, 'invoice', {
        settings: options?.settings,
        forcePreview: options?.forcePreview,
      }),
    );
  }

  return outcomes;
}
