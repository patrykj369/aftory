// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Reference validator for the CSV templates (csv/columns.v1.json). The product import (PSCP-013)
// must accept and reject exactly what this validator does; the contract tests pin that behaviour.

const EXTERNAL_ID = /^[A-Za-z0-9][A-Za-z0-9._:/-]*$/;
const TIMESTAMP = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/;

/** Minimal RFC 4180 parser: quoted fields, doubled quotes, CRLF or LF. Separated by ; when the header is (Excel in many European regions). */
export function parseCsv(text) {
  const rows = [];
  let row = [];
  let field = '';
  let quoted = false;
  const src = text.replace(/^﻿/, '');
  const firstLine = src.split(/[\r\n]/, 1)[0];
  const separator = firstLine.includes(';') && !firstLine.includes(',') ? ';' : ',';
  for (let i = 0; i < src.length; i++) {
    const c = src[i];
    if (quoted) {
      if (c === '"' && src[i + 1] === '"') { field += '"'; i++; }
      else if (c === '"') quoted = false;
      else field += c;
    } else if (c === '"' && field === '') quoted = true;
    else if (c === separator) { row.push(field); field = ''; }
    else if (c === '\n' || c === '\r') {
      if (c === '\r' && src[i + 1] === '\n') i++;
      row.push(field); rows.push(row); row = []; field = '';
    } else field += c;
  }
  if (field !== '' || row.length > 0) { row.push(field); rows.push(row); }
  return rows;
}

/**
 * Validates one CSV file against its column spec. `known` holds ids from referenced files
 * ({ customers: Set, installations: Set }). Returns [{ row, column, code }] (row 1 = header).
 */
export function validateCsv(spec, fileName, text, known = {}) {
  const errors = [];
  const { columns } = spec.files[fileName];
  const rows = parseCsv(text);
  const header = rows[0] ?? [];
  const expected = columns.map((c) => c.name);
  if (header.join(',') !== expected.join(',')) {
    return [{ row: 1, column: '*', code: 'header_mismatch' }];
  }
  if (rows.length - 1 > spec.format.maxRows) errors.push({ row: 0, column: '*', code: 'too_many_rows' });

  const seen = new Map();
  rows.slice(1).forEach((cells, index) => {
    const rowNo = index + 2;
    if (cells.length === 1 && cells[0] === '') return; // trailing empty line
    if (cells.length !== columns.length) { errors.push({ row: rowNo, column: '*', code: 'column_count' }); return; }
    const record = Object.fromEntries(columns.map((c, i) => [c.name, cells[i]]));

    for (const col of columns) {
      const value = record[col.name];
      if (value !== '' && spec.format.formulaPrefixes.includes(value[0])) {
        errors.push({ row: rowNo, column: col.name, code: 'formula_prefix' });
        continue;
      }
      if (value === '') {
        if (col.required) errors.push({ row: rowNo, column: col.name, code: 'required' });
        continue;
      }
      if (col.maxLength && value.length > col.maxLength) errors.push({ row: rowNo, column: col.name, code: 'too_long' });
      if (col.type === 'externalId' && (!EXTERNAL_ID.test(value) || value.length > 128)) errors.push({ row: rowNo, column: col.name, code: 'invalid_id' });
      if (col.type === 'enum' && !col.values.includes(value)) errors.push({ row: rowNo, column: col.name, code: 'invalid_value' });
      if (col.type === 'timestamp' && !(TIMESTAMP.test(value) && !Number.isNaN(Date.parse(value)))) errors.push({ row: rowNo, column: col.name, code: 'invalid_timestamp' });
      if (col.references) {
        const [file] = col.references.split('.');
        if (known[file] && !known[file].has(value)) errors.push({ row: rowNo, column: col.name, code: 'unknown_reference' });
      }
      if (col.requiredWith && record[col.requiredWith] !== '' && value === '') errors.push({ row: rowNo, column: col.name, code: 'required' });
    }
    for (const col of columns) {
      if (col.requiredWith && record[col.requiredWith] !== '' && record[col.name] === '') {
        errors.push({ row: rowNo, column: col.name, code: 'required_with' });
      }
      if (col.unique || col.uniqueWithin) {
        const key = col.uniqueWithin ? `${record[col.uniqueWithin]}|${record[col.name]}` : record[col.name];
        if (seen.has(`${col.name}|${key}`)) errors.push({ row: rowNo, column: col.name, code: 'duplicate' });
        seen.set(`${col.name}|${key}`, rowNo);
      }
    }
  });
  return errors;
}

export function idsOf(spec, fileName, text) {
  const idColumn = spec.files[fileName].columns[0].name;
  const rows = parseCsv(text);
  const i = rows[0].indexOf(idColumn);
  return new Set(rows.slice(1).map((r) => r[i]).filter(Boolean));
}
