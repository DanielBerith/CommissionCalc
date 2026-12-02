const amountFormat = new Intl.NumberFormat("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const numberFormat = new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 });

export const Formats = {
  amount(value: number): string {
    return amountFormat.format(value);
  },

  number(value: number): string {
    return numberFormat.format(value);
  },
};
