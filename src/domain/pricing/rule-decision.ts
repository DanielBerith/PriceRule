/** The kinds of pricing rule, in the order the quote applies them. */
export const PricingRules = ["CustomerPrice", "GroupPriceList", "GeneralPriceList", "BasePrice", "VolumeBreak", "Promotion"] as const;
export type PricingRule = (typeof PricingRules)[number];

/** One rule the quote looked at for a line. unitPrice is the price once an applied rule has been taken into account. */
export interface RuleDecision {
  rule: PricingRule;
  ruleId: number;
  reference: string;
  applied: boolean;
  reason: string;
  unitPrice: number | null;
}

export const RuleDecision = {
  use(rule: PricingRule, ruleId: number, reference: string, unitPrice: number, reason: string): RuleDecision {
    return { rule, ruleId, reference, applied: true, reason, unitPrice };
  },

  skip(rule: PricingRule, ruleId: number, reference: string, reason: string): RuleDecision {
    return { rule, ruleId, reference, applied: false, reason, unitPrice: null };
  },
};
