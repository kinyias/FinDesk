import type { PaperSize } from './printTypes';

export const PAPER_SIZE_OPTIONS: Array<{ value: PaperSize; label: string }> = [
  { value: 'A4', label: 'A4 Dọc (210 × 297 mm)' },
  { value: 'A5', label: 'A5 Dọc (148 × 210 mm)' },
  { value: 'A5Landscape', label: 'A5 Ngang (210 × 148 mm)' },
  { value: 'K80', label: 'K80 Nhiệt (Khổ cuộn 80 mm)' },
];

export function buildPrintPageCss(paperSize: PaperSize): string {
  const pageRule =
    paperSize === 'K80'
      ? '@page { size: 80mm auto; margin: 2mm 3mm; }'
      : paperSize === 'A5'
        ? '@page { size: A5 portrait; margin: 6mm; }'
        : paperSize === 'A5Landscape'
          ? '@page { size: A5 landscape; margin: 6mm 7mm; }'
          : '@page { size: A4 portrait; margin: 9mm; }';

  const baseFontPx =
    paperSize === 'K80' ? '10.5px' : paperSize === 'A5' || paperSize === 'A5Landscape' ? '11.5px' : '12.5px';

  const containerWidth =
    paperSize === 'K80'
      ? '74mm'
      : paperSize === 'A5'
        ? '136mm'
        : paperSize === 'A5Landscape'
          ? '196mm'
          : '192mm';

  return `
${pageRule}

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

.fd-print-sheet {
  width: 100%;
  max-width: ${containerWidth};
  margin: 0 auto;
  padding: ${paperSize === 'K80' ? '2px 0' : '4px 2px'};
  background: #ffffff;
}

.fd-tabular {
  font-variant-numeric: tabular-nums;
}

.fd-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 10px;
  border-bottom: ${paperSize === 'K80' ? '1px dashed #334155' : '1.5px solid #0f172a'};
  padding-bottom: 6px;
  margin-bottom: 8px;
}

.fd-header--k80 {
  display: block;
  text-align: center;
}

.fd-company-name {
  font-weight: 700;
  font-size: ${paperSize === 'K80' ? '12.5px' : '14px'};
  text-transform: uppercase;
  letter-spacing: 0.01em;
}

.fd-doc-title {
  margin: ${paperSize === 'K80' ? '4px 0 2px' : '0 0 2px'};
  font-size: ${paperSize === 'K80' ? '13.5px' : paperSize === 'A4' ? '18px' : '15.5px'};
  font-weight: 800;
  text-transform: uppercase;
  text-align: center;
  letter-spacing: 0.02em;
}

.fd-meta-grid {
  display: grid;
  grid-template-columns: ${paperSize === 'K80' ? '1fr' : '1fr 1fr'};
  gap: 3px 14px;
  margin-bottom: 8px;
  font-size: ${paperSize === 'K80' ? '10px' : '11.5px'};
}

table.fd-table {
  width: 100%;
  border-collapse: collapse;
  table-layout: fixed;
  margin-bottom: 8px;
}

table.fd-table thead {
  display: table-header-group;
}

table.fd-table tfoot {
  display: table-footer-group;
}

table.fd-table tr {
  break-inside: avoid;
  page-break-inside: avoid;
}

table.fd-table th,
table.fd-table td {
  border: ${paperSize === 'K80' ? 'none' : '1px solid #94a3b8'};
  border-bottom: ${paperSize === 'K80' ? '1px dashed #cbd5e1' : '1px solid #94a3b8'};
  padding: ${paperSize === 'K80' ? '3px 2px' : '4px 6px'};
  vertical-align: top;
  word-wrap: break-word;
  overflow-wrap: break-word;
}

table.fd-table th {
  background: ${paperSize === 'K80' ? 'transparent' : '#f1f5f9'};
  border-top: ${paperSize === 'K80' ? '1px dashed #334155' : '1px solid #64748b'};
  border-bottom: ${paperSize === 'K80' ? '1px dashed #334155' : '1px solid #64748b'};
  font-weight: 700;
  font-size: ${paperSize === 'K80' ? '10px' : '11px'};
}

.fd-text-right { text-align: right; }
.fd-text-center { text-align: center; }
.fd-text-left { text-align: left; }

.fd-summary-wrap {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 12px;
  break-inside: avoid;
  page-break-inside: avoid;
  margin-top: 4px;
}

.fd-summary-wrap--k80 {
  display: block;
}

.fd-totals-table {
  width: ${paperSize === 'K80' ? '100%' : '56%'};
  margin-left: ${paperSize === 'K80' ? '0' : 'auto'};
  border-collapse: collapse;
}

.fd-totals-table td {
  padding: 2.5px 0;
  font-size: ${paperSize === 'K80' ? '10.5px' : '12px'};
}

.fd-signatures {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
  text-align: center;
  margin-top: 14px;
  break-inside: avoid;
  page-break-inside: avoid;
}

.fd-sign-space {
  height: 46px;
}

.fd-qr-box {
  border: 1px solid #cbd5e1;
  border-radius: 4px;
  padding: 6px;
  text-align: center;
  background: #ffffff;
  break-inside: avoid;
  page-break-inside: avoid;
}

.fd-footer-note {
  margin-top: 8px;
  padding-top: 5px;
  border-top: 1px dashed #cbd5e1;
  text-align: center;
  font-style: italic;
  font-size: ${paperSize === 'K80' ? '9.5px' : '11px'};
  color: #475569;
  break-inside: avoid;
  page-break-inside: avoid;
}

@media screen {
  body {
    background: #ffffff;
  }
}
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
