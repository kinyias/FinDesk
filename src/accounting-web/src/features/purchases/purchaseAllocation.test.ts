import { describe, expect, it } from 'vitest';
import { allocatePurchasePreview } from './purchaseAllocation';

describe('allocatePurchasePreview', () => {
  it('allocates discount and extra cost proportionally with remainder on last line', () => {
    const preview = allocatePurchasePreview(
      [
        { quantity: 3, unitPrice: 1_000_000, discountAmount: 0 },
        { quantity: 3, unitPrice: 1_000_000, discountAmount: 0 },
        { quantity: 3, unitPrice: 1_000_000, discountAmount: 0 },
      ],
      0,
      100_000,
    );

    expect(preview.subTotal).toBe(9_000_000);
    expect(preview.totalAmount).toBe(9_100_000);
    expect(preview.lines[0].allocatedExtraCost).toBe(33_333.33);
    expect(preview.lines[1].allocatedExtraCost).toBe(33_333.33);
    expect(preview.lines[2].allocatedExtraCost).toBe(33_333.34);
    expect(preview.lines[2].netUnitCost).toBe(1_011_111.1133);
  });

  it('computes net cost accurately when invoice discount exceeds 0', () => {
    const preview = allocatePurchasePreview(
      [
        { quantity: 10, unitPrice: 100_000, discountAmount: 0 },
        { quantity: 20, unitPrice: 150_000, discountAmount: 100_000 },
        { quantity: 5, unitPrice: 220_000, discountAmount: 0 },
      ],
      250_000,
      100_000,
    );

    expect(preview.subTotal).toBe(5_000_000);
    expect(preview.totalAmount).toBe(4_850_000);
    expect(preview.lines[0].netUnitCost).toBe(97_000);
    expect(preview.lines[1].netUnitCost).toBe(140_650);
    expect(preview.lines[2].netUnitCost).toBe(213_400);
  });
});
