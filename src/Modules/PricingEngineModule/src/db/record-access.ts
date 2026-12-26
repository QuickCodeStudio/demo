import { ForbiddenException } from '@nestjs/common';
import { AsyncLocalStorage } from 'node:async_hooks';

export const recordCaller = new AsyncLocalStorage<Record<string, unknown>>();
const prefix = '--qc-access-v1 ';
interface Statement {
  sql: string;
  bindings: { name: string; claim: string; type: string }[];
}
interface Plan {
  args: string[];
  variants: Record<string, Statement>;
  single: boolean;
  write: boolean;
}

function recordId(value: unknown, type: string): unknown {
  if (typeof value !== 'string' || !value.trim()) throw new ForbiddenException();
  if (type === 'Text') return value;
  if (type === 'Guid' && /^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i.test(value)) return value;
  if (/^-?\d{1,19}$/.test(value)) {
    const id = BigInt(value);
    if (type === 'Int32' && BigInt.asIntN(32, id) === id) return Number(id);
    if (type === 'Int64' && BigInt.asIntN(64, id) === id) return id.toString();
  }
  throw new ForbiddenException();
}

export function prepareRecordSql(raw: string, params: Record<string, unknown> | unknown[]) {
  const header = raw.split('\n').find(line => line.startsWith(prefix));
  if (!header) return null;
  const plan: Plan = JSON.parse(header.slice(prefix.length));
  const claims = recordCaller.getStore() ?? {};
  const role = claims.PermissionGroupName;
  const key = claims.record_access === 'system' ? 'system' :
    typeof role === 'string' ? 'role:' + role.toLowerCase() : 'public';
  const statement = plan.variants[key] ?? plan.variants.public;
  if (!statement) throw new ForbiddenException();
  const named: Record<string, unknown> = Array.isArray(params)
    ? Object.fromEntries(plan.args.map((name, i) => [name, params[i] ?? null]))
    : { ...params };
  for (const b of statement.bindings) named[b.name] = recordId(claims[b.claim], b.type);
  return { sql: statement.sql, named, write: plan.write, single: plan.single };
}
