import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { checkCoverage } from '../src/AeroZone.Web/wwwroot/js/price-editor.js';

const vectors = JSON.parse(readFileSync(new URL('./price-coverage-vectors.json', import.meta.url)));
assert.equal(vectors.length, 36, 'The AZ-010 coverage suite requires all 36 shared vectors.');
assert.equal(new Set(vectors.map(vector => vector.name)).size, vectors.length, 'Coverage vector names must be unique.');
for (const { name, day, rows, issues } of vectors) {
    test(name, () => {
        const result = checkCoverage(day, rows.map(([dayType, startMinute, endMinute, pricePerHour]) =>
            ({ dayType, startMinute, endMinute, pricePerHour })));
        assert.equal(result.valid, issues.length === 0);
        assert.deepEqual(result.issues.map(issue =>
            [issue.code, issue.row, issue.field, issue.startMinute, issue.endMinute].join('|')), issues);
    });
}
