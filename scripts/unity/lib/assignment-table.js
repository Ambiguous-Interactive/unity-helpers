"use strict";

const fs = require("node:fs");
const { splitDataRow, parseCell } = require("./extract-perf-metrics");
const { alignTable } = require("./render-perf-deltas");

const header = "| Scenario | Relational Ops/s | Manual Ops/s | Rel/Manual | Iterations |";
const divider = "| --- | ---: | ---: | ---: | ---: |";

function measurement(cell, ratio = false) {
  const decimal = /^(?:\d+|\d{1,3}(?:,\d{3})+)(?:\.\d{1,2})?$/;
  const parsed = parseCell(cell);
  if (
    !(ratio ? /^\d+\.\d{2}x$/.test(cell) : decimal.test(cell)) ||
    !parsed ||
    parsed.value > Number.MAX_SAFE_INTEGER ||
    (!ratio && parsed.value === 0)
  ) {
    throw new Error("Invalid relational benchmark cell.");
  }
  return parsed.value;
}

function render(output) {
  // The fixture emits one header and divider followed by contiguous HTML rows.
  // A partial table must never borrow the missing values from a different one.
  const lines = output.split(/\r?\n/).map((line) => line.trim());
  const start = lines.indexOf(header);
  if (start < 0 || lines[start + 1] !== divider) {
    throw new Error("Missing or invalid assignment metric headers.");
  }
  const labels = ["Parent", "Child", "Sibling"].flatMap((relation) =>
    ["Single", "Array", "List", "HashSet"].map((shape) => relation + " - " + shape)
  );
  const measured = new Map();
  const rates = new Intl.NumberFormat("en-US", { maximumFractionDigits: 2 });
  for (const [index, line] of lines.entries()) {
    if (index === start || index === start + 1) continue;
    if (index < start || index >= start + 2 + labels.length) {
      if (/^(?:\||<tr\b)/i.test(line)) {
        throw new Error("Unexpected benchmark scenario or table.");
      }
      continue;
    }
    // The fixture emits exactly five HTML cells. A permissive split alone
    // would discard an unterminated trailing cell or an extra Markdown field.
    if (!/^<tr>(?:<td align="(?:left|right)">[^<>]+<\/td>){5}<\/tr>$/.test(line)) {
      throw new Error("Incomplete or malformed assignment scenario.");
    }
    const cells = splitDataRow(line);
    if (!cells || cells.length !== 5 || measured.has(cells[0]) || !labels.includes(cells[0])) {
      throw new Error("Duplicate or invalid assignment scenario.");
    }
    const [label, left, right, factor, iterations] = cells;
    const relational = measurement(left);
    const manual = measurement(right);
    const ratio = measurement(factor, true);
    if (!Number.isSafeInteger(measurement(iterations))) {
      throw new Error("Expected an integer iteration count for " + label);
    }
    // Allow for rounding the ratio to two places and each rate to its printed precision.
    const halfUnit = (value) => 0.5 / 10 ** (value.split(".")[1]?.length ?? 0);
    const low = (relational - halfUnit(left)) / (manual + halfUnit(right));
    const high = (relational + halfUnit(left)) / (manual - halfUnit(right));
    if (ratio + 0.005 < low || ratio - 0.005 > high) {
      throw new Error("Inconsistent throughput ratio for " + label);
    }
    measured.set(label, [label, rates.format(relational), rates.format(manual), factor]);
  }
  if (measured.size !== labels.length) {
    throw new Error("Missing assignment scenarios.");
  }
  return alignTable([
    ["Scenario", "Relational Ops/s", "Manual Ops/s", "Rel/Manual"],
    ...labels.map((label) => measured.get(label))
  ]);
}

try {
  process.stdout.write(render(fs.readFileSync(0, "utf8")) + "\n");
} catch (error) {
  process.stderr.write(error.message + "\n");
  process.exitCode = 1;
}
