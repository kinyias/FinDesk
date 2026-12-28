import type { PaperSize } from './printTypes';

export const PAPER_SIZE_OPTIONS: Array<{ value: PaperSize; label: string }> = [
  { value: 'A4', label: 'A4 Dọc (210 × 297 mm)' },
  { value: 'A5', label: 'A5 Dọc (148 × 210 mm)' },
  { value: 'A5Landscape', label: 'A5 Ngang (210 × 148 mm)' },
  { value: 'K80', label: 'K80 Nhiệt (Khổ cuộn 80 mm)' },
];

export function resolvePageRule(paperSize: PaperSize, isPreview = false): string {
  if (isPreview) {
    return `@page {
  size: auto;
  margin: 0;
  @top-left { content: none; }
  @top-center { content: none; }
  @top-right { content: none; }
  @bottom-left { content: none; }
  @bottom-center { content: none; }
  @bottom-right { content: none; }
}`;
  }
  if (paperSize === 'K80') {
    return '@page { size: 80mm auto; margin: 2mm 3mm; }';
  }
  if (paperSize === 'A5') {
    return '@page { size: A5 portrait; margin: 6mm; }';
  }
  if (paperSize === 'A5Landscape') {
    return '@page { size: A5 landscape; margin: 6mm 7mm; }';
  }
  return '@page { size: A4 portrait; margin: 9mm; }';
}

function getPaperMetrics(paperSize: PaperSize) {
  const isK80 = paperSize === 'K80';
  const baseFontPx =
    isK80 ? '10.5px' : paperSize === 'A5' || paperSize === 'A5Landscape' ? '11.5px' : '12.5px';
  const containerWidth = isK80
    ? '74mm'
    : paperSize === 'A5'
      ? '136mm'
      : paperSize === 'A5Landscape'
        ? '196mm'
        : '192mm';
  const previewFullWidth = isK80
    ? '80mm'
    : paperSize === 'A5'
      ? '148mm'
      : paperSize === 'A5Landscape'
        ? '210mm'
        : '210mm';
  const previewSheetPadding = isK80
    ? '2mm 3mm'
    : paperSize === 'A5'
      ? '6mm'
      : paperSize === 'A5Landscape'
        ? '6mm 7mm'
        : '9mm';
  return { isK80, baseFontPx, containerWidth, previewFullWidth, previewSheetPadding };
}

export function buildPrintPageCss(
  paperSize: PaperSize,
  options?: { scopeSelector?: string },
): string {
  const scope = options?.scopeSelector?.trim() || '';
  const isScopedPreview = Boolean(scope);
  const pageRule = resolvePageRule(paperSize, isScopedPreview);
  const { isK80, baseFontPx, containerWidth, previewFullWidth, previewSheetPadding } =
    getPaperMetrics(paperSize);
  const p = scope ? `${scope} ` : '';
  const sheetMaxWidth = isScopedPreview ? previewFullWidth : containerWidth;
  const sheetPadding = isScopedPreview
    ? previewSheetPadding
    : isK80
      ? '2px 0'
      : '4px 2px';

  const baseRules = scope
    ? `
@media screen {
  ${scope} {
    display: none !important;
  }
}

${scope} {
  color: #0f172a;
  background: #ffffff;
  font-family: "Be Vietnam Pro", "Inter", "Segoe UI", Arial, sans-serif;
  font-size: ${baseFontPx};
  line-height: 1.38;
}

${scope} * {
  box-sizing: border-box;
  -webkit-print-color-adjust: exact;
  print-color-adjust: exact;
}
`
    : `
* {
  box-sizing: border-box;
  -webkit-print-color-adjust: exact;
  print-color-adjust: exact;
}

html, body {
  margin: 0;
  padding: 0;
  background: #ffffff;
  color: #0f172a;
  font-family: "Be Vietnam Pro", "Inter", "Segoe UI", Arial, sans-serif;
  font-size: ${baseFontPx};
  line-height: 1.38;
}
`;

  const screenTail = scope
    ? ''
    : `
@media screen {
  body {
    background: #ffffff;
  }
}
`;

  return `
${pageRule}

${baseRules}

${p}.fd-print-sheet {
  width: 100%;
  max-width: ${sheetMaxWidth};
  margin: 0 auto;
  padding: ${sheetPadding};
  background: #ffffff;
  color: #0f172a;
  font-size: ${baseFontPx};
  line-height: 1.38;
}

${p}.fd-tabular {
  font-variant-numeric: tabular-nums;
}

${p}.no-break {
  break-inside: avoid;
  page-break-inside: avoid;
}

${p}.fd-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 10px;
  border-bottom: ${isK80 ? '1px dashed #334155' : '1.5px solid #0f172a'};
  padding-bottom: 6px;
  margin-bottom: 8px;
}

${p}.fd-header--k80 {
  display: block;
  text-align: center;
}

${p}.fd-company-name {
  font-weight: 700;
  font-size: ${isK80 ? '12.5px' : '14px'};
  text-transform: uppercase;
  letter-spacing: 0.01em;
}

${p}.fd-doc-title {
  margin: ${isK80 ? '4px 0 2px' : '0 0 2px'};
  font-size: ${isK80 ? '13.5px' : paperSize === 'A4' ? '18px' : '15.5px'};
  font-weight: 800;
  text-transform: uppercase;
  text-align: center;
  letter-spacing: 0.02em;
}

${p}.fd-meta-grid {
  display: grid;
  grid-template-columns: ${isK80 ? '1fr' : '1fr 1fr'};
  gap: 3px 14px;
  margin-bottom: 8px;
  font-size: ${isK80 ? '10px' : '11.5px'};
}

${p}table.fd-table {
  width: 100%;
  border-collapse: collapse;
  table-layout: fixed;
  margin-bottom: 8px;
}

${p}table.fd-table thead {
  display: table-header-group;
}

${p}table.fd-table tfoot {
  display: table-footer-group;
}

${p}table.fd-table tr {
  break-inside: avoid;
  page-break-inside: avoid;
}

${p}table.fd-table th,
${p}table.fd-table td {
  border: ${isK80 ? 'none' : '1px solid #94a3b8'};
  border-bottom: ${isK80 ? '1px dashed #cbd5e1' : '1px solid #94a3b8'};
  padding: ${isK80 ? '3px 2px' : '4px 6px'};
  vertical-align: top;
  word-wrap: break-word;
  overflow-wrap: break-word;
}

${p}table.fd-table th {
  background: ${isK80 ? 'transparent' : '#f1f5f9'};
  border-top: ${isK80 ? '1px dashed #334155' : '1px solid #64748b'};
  border-bottom: ${isK80 ? '1px dashed #334155' : '1px solid #64748b'};
  font-weight: 700;
  font-size: ${isK80 ? '10px' : '11px'};
}

${p}table.fd-table--auto {
  table-layout: auto;
}

${p}table.fd-table th.fd-nowrap,
${p}table.fd-table td.fd-nowrap {
  white-space: nowrap;
  word-wrap: normal;
  overflow-wrap: normal;
}

${p}table.fd-table--auto th.fd-col-fit,
${p}table.fd-table--auto td.fd-col-fit {
  width: 1%;
}

${p}table.fd-table th.fd-col-tight,
${p}table.fd-table td.fd-col-tight {
  padding-left: 2px;
  padding-right: 2px;
}

${p}.fd-text-right { text-align: right; }
${p}.fd-text-center { text-align: center; }
${p}.fd-text-left { text-align: left; }

${p}.fd-summary-wrap {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 12px;
  break-inside: avoid;
  page-break-inside: avoid;
  margin-top: 4px;
}

${p}.fd-summary-wrap--k80 {
  display: block;
}

${p}.fd-totals-table {
  width: ${isK80 ? '100%' : '56%'};
  margin-left: ${isK80 ? '0' : 'auto'};
  border-collapse: collapse;
}

${p}.fd-totals-table td {
  padding: 2.5px 0;
  font-size: ${isK80 ? '10.5px' : '12px'};
}

${p}.fd-signatures {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
  text-align: center;
  margin-top: 14px;
  break-inside: avoid;
  page-break-inside: avoid;
}

${p}.fd-sign-space {
  height: 46px;
}

${p}.fd-qr-box {
  border: 1px solid #cbd5e1;
  border-radius: 4px;
  padding: 6px;
  text-align: center;
  background: #ffffff;
  break-inside: avoid;
  page-break-inside: avoid;
}

${p}.fd-footer-note {
  margin-top: 8px;
  padding-top: 5px;
  border-top: 1px dashed #cbd5e1;
  text-align: center;
  font-style: italic;
  font-size: ${isK80 ? '9.5px' : '11px'};
  color: #475569;
  break-inside: avoid;
  page-break-inside: avoid;
}

${screenTail}
`;
}

export function wrapStandalonePrintHtml(
  title: string,
  markupHtml: string,
  paperSize: PaperSize,
): string {
  const safeTitle = title.replace(/[<>&"]/g, '');
  const css = buildPrintPageCss(paperSize);
  return `<!DOCTYPE html>
<html lang="vi">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>${safeTitle}</title>
  <style>${css}</style>
</head>
<body>
  ${markupHtml}
</body>
</html>`;
}
