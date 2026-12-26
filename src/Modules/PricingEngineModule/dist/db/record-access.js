"use strict";
Object.defineProperty(exports, "__esModule", { value: true });
exports.recordCaller = void 0;
exports.prepareRecordSql = prepareRecordSql;
const common_1 = require("@nestjs/common");
const node_async_hooks_1 = require("node:async_hooks");
exports.recordCaller = new node_async_hooks_1.AsyncLocalStorage();
const prefix = '--qc-access-v1 ';
function recordId(value, type) {
    if (typeof value !== 'string' || !value.trim())
        throw new common_1.ForbiddenException();
    if (type === 'Text')
        return value;
    if (type === 'Guid' && /^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i.test(value))
        return value;
    if (/^-?\d{1,19}$/.test(value)) {
        const id = BigInt(value);
        if (type === 'Int32' && BigInt.asIntN(32, id) === id)
            return Number(id);
        if (type === 'Int64' && BigInt.asIntN(64, id) === id)
            return id.toString();
    }
    throw new common_1.ForbiddenException();
}
function prepareRecordSql(raw, params) {
    const header = raw.split('\n').find(line => line.startsWith(prefix));
    if (!header)
        return null;
    const plan = JSON.parse(header.slice(prefix.length));
    const claims = exports.recordCaller.getStore() ?? {};
    const role = claims.PermissionGroupName;
    const key = claims.record_access === 'system' ? 'system' :
        typeof role === 'string' ? 'role:' + role.toLowerCase() : 'public';
    const statement = plan.variants[key] ?? plan.variants.public;
    if (!statement)
        throw new common_1.ForbiddenException();
    const named = Array.isArray(params)
        ? Object.fromEntries(plan.args.map((name, i) => [name, params[i] ?? null]))
        : { ...params };
    for (const b of statement.bindings)
        named[b.name] = recordId(claims[b.claim], b.type);
    return { sql: statement.sql, named, write: plan.write, single: plan.single };
}
//# sourceMappingURL=record-access.js.map