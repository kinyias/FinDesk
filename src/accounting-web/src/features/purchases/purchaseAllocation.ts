export interface PurchaseAllocationLineInput {
  quantity: number;
  unitPrice: number;
  discountAmount: number;
}

export interface PurchaseAllocationLineResult {
  totalLineAmount: number;
  allocatedDiscount: number;
  allocatedExtraCost: number;
  allocatedNetCost: number;
  effectiveTotalCost: number;
  netUnitCost: number;
}

export interface PurchaseAllocationPreview {
  subTotal: number;
  discount: number;
  extraCost: number;
  totalAmount: number;
  lines: PurchaseAllocationLineResult[];
}

function roundDecimal(value: number, scale: number): number {
  const factor = 10 ** scale;
  return Math.round((value + Number.EPSILON) * factor) / factor;
}

export function roundMoney(value: number): number {
  return roundDecimal(value, 2);
}

export function roundQtyOrUnitPrice(value: number): number {
  return roundDecimal(value, 4);
}

export function allocateProportionally(
  totalToAllocate: number,
  weights: number[],
  scale = 2,
): number[] {
  if (weights.length === 0) {
    return [];
  }

  const roundedTotal = roundDecimal(totalToAllocate, scale);
  const allocations = new Array<number>(weights.length).fill(0);

  if (roundedTotal === 0) {
    return allocations;
  }

  let totalWeight = 0;
  let lastPositiveIndex = -1;

  for (let i = 0; i < weights.length; i++) {
    const w = Math.max(0, weights[i] || 0);
    totalWeight += w;
    if (w > 0) {
      lastPositiveIndex = i;
    }
  }

  if (totalWeight <= 0) {
    const equalShare = roundDecimal(roundedTotal / weights.length, scale);
    let running = 0;
    for (let i = 0; i < weights.length - 1; i++) {
      allocations[i] = equalShare;
      running += equalShare;
    }
    allocations[allocations.length - 1] = roundDecimal(roundedTotal - running, scale);
    return allocations;
  }

  let allocatedSum = 0;
  for (let i = 0; i < weights.length; i++) {
    if (i === lastPositiveIndex) {
      continue;
    }
    const w = Math.max(0, weights[i] || 0);
    if (w === 0) {
      allocations[i] = 0;
      continue;
    }
    const share = roundDecimal((roundedTotal * w) / totalWeight, scale);
    allocations[i] = share;
    allocatedSum += share;
  }

  allocations[lastPositiveIndex] = roundDecimal(roundedTotal - allocatedSum, scale);
  return allocations;
}

export function allocatePurchasePreview(
  lines: PurchaseAllocationLineInput[],
  invoiceDiscount: number,
  extraCost: number,
): PurchaseAllocationPreview {
  if (lines.length === 0) {
    return {
      subTotal: 0,
      discount: roundMoney(Math.max(0, invoiceDiscount || 0)),
      extraCost: roundMoney(Math.max(0, extraCost || 0)),
      totalAmount: roundMoney(Math.max(0, extraCost || 0)),
      lines: [],
    };
  }

  const lineAmounts: number[] = [];
  const quantities: number[] = [];
  let subTotal = 0;

  for (const line of lines) {
    const qty = Math.max(0, roundQtyOrUnitPrice(line.quantity || 0));
    const unitPrice = Math.max(0, roundQtyOrUnitPrice(line.unitPrice || 0));
    const discount = Math.max(0, roundMoney(line.discountAmount || 0));
    const amount = Math.max(0, roundMoney(qty * unitPrice - discount));
    quantities.push(qty);
    lineAmounts.push(amount);
    subTotal = roundMoney(subTotal + amount);
  }

  const safeDiscount = Math.min(subTotal, Math.max(0, roundMoney(invoiceDiscount || 0)));
  const safeExtra = Math.max(0, roundMoney(extraCost || 0));
  const weights = subTotal > 0 ? lineAmounts : quantities;

  const allocatedDiscounts = allocateProportionally(safeDiscount, weights, 2);
  const allocatedExtras = allocateProportionally(safeExtra, weights, 2);

  const allocatedLines: PurchaseAllocationLineResult[] = lines.map((_, i) => {
    const lineDiscountShare = allocatedDiscounts[i] ?? 0;
    const lineExtraShare = allocatedExtras[i] ?? 0;
    const allocatedNetCost = roundMoney(lineExtraShare - lineDiscountShare);
    const effectiveTotalCost = Math.max(0, roundMoney(lineAmounts[i] + allocatedNetCost));
    const qty = quantities[i] > 0 ? quantities[i] : 1;
    const netUnitCost = roundQtyOrUnitPrice(effectiveTotalCost / qty);

    return {
      totalLineAmount: lineAmounts[i],
      allocatedDiscount: lineDiscountShare,
      allocatedExtraCost: lineExtraShare,
      allocatedNetCost,
      effectiveTotalCost,
      netUnitCost,
    };
  });

  const totalAmount = Math.max(0, roundMoney(subTotal - safeDiscount + safeExtra));

  return {
    subTotal,
    discount: safeDiscount,
    extraCost: safeExtra,
    totalAmount,
    lines: allocatedLines,
  };
}
