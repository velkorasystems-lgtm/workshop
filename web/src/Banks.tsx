import { useQuery } from "@tanstack/react-query";
import { api } from "./api";

export interface BankAccountRow { id: number; name: string; bank: string; branch: string; accountNo: string; isActive: boolean; balance: number }
export type CardKind = "Debit" | "Credit";
export interface CardRow { id: number; last4: string; bank: string; bankAccountId: number | null; account: string; isActive: boolean; kind: CardKind; owed: number }
export interface BanksView { accounts: BankAccountRow[]; cards: CardRow[] }

/** The garage's bank accounts and cards, for the boxes that ask where money came from or went. */
export function useBanks() {
  const q = useQuery({ queryKey: ["banks"], queryFn: () => api.get<BanksView>("/api/banks"), staleTime: 60_000 });
  const accounts = (q.data?.accounts ?? []).filter((a) => a.isActive);
  const cards = (q.data?.cards ?? []).filter((c) => c.isActive);
  return { data: q.data, accounts, cards };
}

export const accountLabel = (a: BankAccountRow) => `${a.name}${a.bank ? `, ${a.bank}` : ""}${a.accountNo ? ` ${a.accountNo}` : ""}`;
export const cardLabel = (c: CardRow) => `${c.bank} ${c.kind === "Credit" ? "credit" : "debit"} card ending ${c.last4}`;

/**
 * Where a payment comes from: "petty", "cash", "bank:ID" or "card:ID". With one bank account and no cards it is just
 * cash or bank, as before.
 */
export type Source = string;

export function SourceSelect({ value, onChange, petty = true, cards = true, id }: { value: Source; onChange: (v: Source) => void; petty?: boolean; cards?: boolean; id?: string }) {
  const b = useBanks();
  return (
    <select id={id} className="inp" value={value} onChange={(e) => onChange(e.target.value)}>
      {petty ? <option value="petty">Petty cash</option> : null}
      <option value="cash">Cash in hand</option>
      {b.accounts.map((a) => <option key={a.id} value={`bank:${a.id}`}>{b.accounts.length === 1 ? "Bank" : `Bank, ${accountLabel(a)}`}</option>)}
      {cards ? b.cards.map((c) => <option key={c.id} value={`card:${c.id}`}>{cardLabel(c)}</option>) : null}
    </select>
  );
}

/** The bank account a bank or card payment goes into, shown only when the garage has more than one. */
export function AccountSelect({ value, onChange, label = "Into which account" }: { value: string; onChange: (v: string) => void; label?: string }) {
  const b = useBanks();
  if (b.accounts.length <= 1) return null;
  return (
    <div className="field"><label>{label}</label>
      <select className="inp" value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">{accountLabel(b.accounts[0])}</option>
        {b.accounts.slice(1).map((a) => <option key={a.id} value={a.id}>{accountLabel(a)}</option>)}
      </select></div>
  );
}

/** The ledger account and the bank account or card a source stands for, as the server takes them. */
export function sourcePayload(s: Source): { paidFrom: number; bankAccountId: number | null; cardId: number | null } {
  if (s === "petty") return { paidFrom: 1005, bankAccountId: null, cardId: null };
  if (s === "cash") return { paidFrom: 1000, bankAccountId: null, cardId: null };
  const [k, id] = s.split(":");
  return k === "card" ? { paidFrom: 1010, bankAccountId: null, cardId: Number(id) } : { paidFrom: 1010, bankAccountId: Number(id) || null, cardId: null };
}
