import { formatDateTime, formatQty } from '../utils/formatters';
import type { DeliveryNotePrintData, PaperSize } from './printTypes';

export interface DeliveryNoteTemplateProps {
  data: DeliveryNotePrintData;
  paperSize?: PaperSize;
}

/**
 * Mẫu 1: PHIẾU GIAO HÀNG (Dành cho thủ kho, tài xế và người nhận kiểm đếm).
 * Tuyệt đối chỉ nhận DeliveryNotePrintData (không nhận giá, chiết khấu hay công nợ).
 */
export function DeliveryNoteTemplate({ data, paperSize = 'A5' }: DeliveryNoteTemplateProps) {
  const isK80 = paperSize === 'K80';

  return (
    <div className="fd-print-sheet" data-template="delivery-note" data-paper={paperSize}>
      <div className={isK80 ? 'fd-header fd-header--k80' : 'fd-header'}>
        <div>
          <div className="fd-company-name">{data.companyName}</div>
          {data.companyAddress && (
            <div style={{ fontSize: isK80 ? '9.5px' : '11px', color: '#475569' }}>
              ĐC: {data.companyAddress}
            </div>
          )}
          {data.companyPhone && (
            <div style={{ fontSize: isK80 ? '9.5px' : '11px', color: '#475569' }}>
              ĐT: {data.companyPhone}
            </div>
          )}
        </div>
        {!isK80 && (
          <div style={{ textAlign: 'right', flexShrink: 0 }}>
            <div style={{ fontWeight: 700, fontSize: '12px' }} className="fd-tabular">
              Số: {data.code}
            </div>
            <div style={{ fontSize: '11px', color: '#475569' }} className="fd-tabular">
              {formatDateTime(data.invoiceDate)}
            </div>
          </div>
        )}
      </div>

      <h2 className="fd-doc-title">PHIẾU GIAO HÀNG</h2>
      <div
        style={{
          textAlign: 'center',
          fontSize: isK80 ? '9.5px' : '11px',
          color: '#475569',
          marginBottom: '8px',
        }}
      >
        {isK80
          ? `Số: ${data.code} · ${formatDateTime(data.invoiceDate)}`
          : '(Bản kiểm đếm kho & giao nhận — Không hiển thị giá)'}
      </div>

      <div className="fd-meta-grid">
        <div>
          Khách hàng: <strong>{data.customerName}</strong> ({data.customerCode})
        </div>
        <div>
          Người nhận: <strong>{data.recipientName}</strong>
        </div>
        <div>
          SĐT giao hàng: <strong className="fd-tabular">{data.deliveryPhone}</strong>
        </div>
        <div>Người lập phiếu: {data.createdBy}</div>
        <div style={isK80 ? undefined : { gridColumn: '1 / -1' }}>
          Địa chỉ giao: <strong>{data.deliveryAddress}</strong>
        </div>
        {data.notes && (
          <div style={isK80 ? undefined : { gridColumn: '1 / -1' }}>Ghi chú đơn: {data.notes}</div>
        )}
      </div>

      {isK80 ? (
        <table className="fd-table">
          <thead>
            <tr>
              <th className="fd-text-left" style={{ width: '58%' }}>
                Hàng hóa / Quy cách
              </th>
              <th className="fd-text-center" style={{ width: '18%' }}>
                ĐVT
              </th>
              <th className="fd-text-right" style={{ width: '24%' }}>
                SL
              </th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((item) => (
              <tr key={`${item.lineNumber}-${item.productSku}`}>
                <td className="fd-text-left">
                  <div style={{ fontWeight: 600 }}>
                    {item.lineNumber}. {item.productName}
                  </div>
                  <div style={{ fontSize: '9.5px', color: '#475569' }}>
                    {item.productSku}
                    {item.specification ? ` · ${item.specification}` : ''}
                    {item.notes ? ` · ${item.notes}` : ''}
                  </div>
                </td>
                <td className="fd-text-center">{item.unitName}</td>
                <td className="fd-text-right fd-tabular" style={{ fontWeight: 700 }}>
                  {formatQty(item.quantity)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <table className="fd-table">
          <thead>
            <tr>
              <th className="fd-text-center" style={{ width: '7%' }}>
                STT
              </th>
              <th className="fd-text-left" style={{ width: '15%' }}>
                Mã hàng
              </th>
              <th className="fd-text-left" style={{ width: '34%' }}>
                Tên hàng hóa
              </th>
              <th className="fd-text-center" style={{ width: '10%' }}>
                ĐVT
              </th>
              <th className="fd-text-right" style={{ width: '12%' }}>
                Số lượng
              </th>
              <th className="fd-text-left" style={{ width: '22%' }}>
                Quy cách / Ghi chú
              </th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((item) => (
              <tr key={`${item.lineNumber}-${item.productSku}`}>
                <td className="fd-text-center fd-tabular">{item.lineNumber}</td>
                <td className="fd-text-left fd-tabular" style={{ fontWeight: 600 }}>
                  {item.productSku}
                </td>
                <td className="fd-text-left" style={{ fontWeight: 500 }}>
                  {item.productName}
                </td>
                <td className="fd-text-center">{item.unitName}</td>
                <td className="fd-text-right fd-tabular" style={{ fontWeight: 700 }}>
                  {formatQty(item.quantity)}
                </td>
                <td className="fd-text-left" style={{ color: '#475569' }}>
                  {[item.specification, item.notes].filter(Boolean).join(' · ') || '—'}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      <div
        className="no-break"
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          padding: '5px 8px',
          background: '#f8fafc',
          border: '1px solid #cbd5e1',
          fontWeight: 700,
        }}
      >
        <span>Tổng cộng số mặt hàng: {data.items.length}</span>
        <span className="fd-tabular">Tổng số lượng giao: {formatQty(data.totalQuantity)}</span>
      </div>

      {isK80 ? (
        <div
          className="no-break"
          style={{
            display: 'grid',
            gridTemplateColumns: '1fr 1fr',
            gap: '8px',
            textAlign: 'center',
            marginTop: '10px',
          }}
        >
          <div>
            <strong>Người giao</strong>
            <div style={{ height: '32px' }} />
            <div style={{ fontSize: '9px', color: '#64748b' }}>(Ký tên)</div>
          </div>
          <div>
            <strong>Người nhận</strong>
            <div style={{ height: '32px' }} />
            <div style={{ fontSize: '9px', color: '#64748b' }}>(Ký nhận đủ hàng)</div>
          </div>
        </div>
      ) : (
        <div className="fd-signatures">
          <div>
            <strong>Người lập phiếu</strong>
            <div style={{ fontSize: '10.5px', color: '#64748b' }}>(Ký, họ tên)</div>
            <div className="fd-sign-space" />
            <div style={{ fontSize: '11px' }}>{data.createdBy}</div>
          </div>
          <div>
            <strong>Người giao hàng</strong>
            <div style={{ fontSize: '10.5px', color: '#64748b' }}>(Ký, họ tên)</div>
            <div className="fd-sign-space" />
          </div>
          <div>
            <strong>Người nhận hàng</strong>
            <div style={{ fontSize: '10.5px', color: '#64748b' }}>(Kiểm đủ hàng, ký tên)</div>
            <div className="fd-sign-space" />
          </div>
        </div>
      )}

      {data.footerNote && <div className="fd-footer-note">{data.footerNote}</div>}
    </div>
  );
}
