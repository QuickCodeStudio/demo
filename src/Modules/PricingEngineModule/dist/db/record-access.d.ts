import { AsyncLocalStorage } from 'node:async_hooks';
export declare const recordCaller: AsyncLocalStorage<Record<string, unknown>>;
export declare function prepareRecordSql(raw: string, params: Record<string, unknown> | unknown[]): {
    sql: string;
    named: Record<string, unknown>;
    write: boolean;
    single: boolean;
} | null;
