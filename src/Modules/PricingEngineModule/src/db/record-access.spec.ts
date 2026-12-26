import { ForbiddenException } from '@nestjs/common';
import { prepareRecordSql, recordCaller } from './record-access';

const raw = `-- generated
--qc-access-v1 {"args":["id"],"write":false,"single":true,"variants":{"role:seller":{"sql":"SELECT id FROM t WHERE seller_id=@owner AND id=@id","bindings":[{"name":"owner","claim":"record:SELLERID","type":"Int32"}]}}}`;

test('record ids come only from verified claims, including concurrent requests', async () => {
  expect(() => prepareRecordSql(raw, { owner: 99 })).toThrow(ForbiddenException);
  for (const value of [undefined, 'bad', '2147483648']) {
    recordCaller.run({ PermissionGroupName: 'Seller', 'record:SELLERID': value }, () => {
      expect(() => prepareRecordSql(raw, [99])).toThrow(ForbiddenException);
    });
  }
  await Promise.all(['42', '99'].map(id =>
    recordCaller.run({ PermissionGroupName: 'Seller', 'record:SELLERID': id }, async () => {
      await Promise.resolve();
      expect(prepareRecordSql(raw, { owner: 1 })?.named.owner).toBe(Number(id));
      expect(prepareRecordSql(raw, [123])?.named).toEqual({ id: 123, owner: Number(id) });
    })));
});
