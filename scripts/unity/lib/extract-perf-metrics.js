"use strict";

// cspell:ignore apos quot CDATA

/*
 * extract-perf-metrics.js
 * -----------------------
 * Pure-Node (Node 22, zero deps) extractor that reads one or more NUnit3
 * results.xml files emitted by the Unity Benchmarks CI job and normalizes the
 * perf numbers into a flat JSON array:
 *
 *   [{ test, sampleGroup, unit, median, min, max, stddev, sampleCount,
 *      unityVersion, testMode }]
 *
 * ---------------------------------------------------------------------------
 * WHAT unity-helpers ACTUALLY EMITS (verified against the source, NOT a guess)
 * ---------------------------------------------------------------------------
 * unity-helpers' perf tests under Tests/Runtime/Performance/ do NOT use Unity's
 * com.unity.test-framework.performance package. There is no `Measure.Method`,
 * no `SampleGroup`, and the perf asmdef
 * (WallstopStudios.UnityHelpers.Tests.Runtime.Performance.asmdef) does not
 * reference Unity.PerformanceTesting. Instead every perf test uses a raw
 * `System.Diagnostics.Stopwatch` and prints results with
 * `UnityEngine.Debug.Log(...)`, almost always as a GitHub-flavored Markdown
 * TABLE, emitted one row per Debug.Log call. Concrete examples from the repo:
 *
 *   ProtoEqualsPerformanceTests.CompareProtoEqualsSmallMediumLarge:
 *     | Payload | Optimized ProtoEquals (ms) | Classic ProtoEquals (ms) | Speedup |
 *     | ------- | -------------------------:| ------------------------:| -------:|
 *     | Small   |                        12 |                       45 |   3.75x |
 *
 *   ProtoSerializationPerformanceTests.CompareSerializeSmallMediumLarge:
 *     | Payload | WallstopProto (ms) | protobuf-net (ms) | Speedup | Size (bytes) |
 *     | ...
 *
 *   SpatialTree2DPerformanceTests.Benchmark (per-dataset tables):
 *     | Construction | RTree | Quadtree | KDTree | ... |
 *     | ---          | ---   | ---      | ---    | ... |
 *     | Build        | 12,345 (0.003s) | ...               |
 *
 * The Unity test runner captures per-test `Debug.Log` output, and the
 * standalone player writer in scripts/unity/run-ci-tests.ps1 serializes results
 * with NUnit3's `TestResult.ToXml(recursive: true)`. NUnit3 puts captured
 * console output in an `<output>` CDATA child of each `<test-case>`. So the
 * perf numbers live in `<test-case><output><![CDATA[ ...markdown tables... ]]>`.
 *
 * Because the column schema differs per test family (Optimized/Classic/Speedup
 * vs WallstopProto/protobuf-net/Size vs per-tree columns), we do NOT hardcode any family.
 * The extractor is FORMAT-AGNOSTIC over Markdown tables: for every detected
 * table it emits one metric per numeric data cell, keyed as
 *
 *     sampleGroup = "<RowLabel> / <ColumnHeader>"
 *     unit        = parsed from the column header, e.g. "(ms)" -> "ms"
 *     median      = the numeric value of the cell (min/max/stddev = null,
 *                   sampleCount = null, because Stopwatch tables report a single
 *                   aggregate number, not a Unity SampleGroup distribution)
 *
 * This is the documented, intentional shape: these are single-sample aggregate
 * timings, so only `median` is populated and the delta tool compares medians.
 *
 * ---------------------------------------------------------------------------
 * FALLBACKS (also documented + tested)
 * ---------------------------------------------------------------------------
 * 1. Unity SampleGroup JSON: IF a future test ever does adopt
 *    com.unity.test-framework.performance, that framework writes a
 *    `<property name="performanceTestResults" value="<json>"/>` (older builds
 *    used name "performanceData"/"PerformanceTestResults"). We parse that JSON
 *    shape too (SampleGroups with Median/Min/Max/StandardDeviation/Unit/
 *    SampleCount). This path is dormant today but future-proofs the extractor.
 *
 * 2. Plain "Stopwatch / WriteLine" timing lines NOT inside a Markdown table.
 *    Some logs print free-form lines such as:
 *        "Foo took 12.34 ms"
 *        "Bar: 1234 ns"
 *        "Baz elapsed 0.50s"
 *    Sample records carry a batch count followed by ns=<duration>. Use the
 *    duration and retain the scenario and round as the label. Other lines
 *    use the documented regex TIMING_LINE_RE below: a label, then a
 *    number, then a recognized time unit (ns|us|µs|ms|s) at a word boundary.
 *    These become sampleGroup = "<label>" with the parsed unit + median.
 *    Markdown table rows are matched FIRST and excluded from this fallback so a
 *    cell is never double-counted.
 *
 * unityVersion + testMode are NOT in the XML body; they are taken from the
 * staged file name (results-<unityVersion>-<testMode>.xml) or from
 * --unity-version / --test-mode flags. They may be null when unknown.
 *
 * ---------------------------------------------------------------------------
 * USAGE
 *   node extract-perf-metrics.js <results.xml> [<results2.xml> ...] \
 *        [--unity-version <v>] [--test-mode <m>] [--output <path>]
 *   node extract-perf-metrics.js --self-test
 *
 * Files named results-<v>-<mode>.xml have their unityVersion/testMode inferred
 * automatically; explicit flags override the inference for ALL inputs.
 */

const fs = require("fs");
const path = require("path");

// A label, then a number (with optional thousands separators / decimals /
// sign), then a recognized time unit at a word boundary. Anchored loosely so
// it matches "Foo took 12.34 ms", "Bar: 1,234 ns", "Baz elapsed 0.5s".
const TIMING_LINE_RE =
  /^(?<label>.*?\S)\s*[:=]?\s*(?<value>[-+]?\d[\d,]*(?:\.\d+)?)\s*(?<unit>ns|us|µs|ms|s)\b/i;
const SAMPLE_LINE_RE =
  /^(?<label>\S+-sample\s+.+?)\s+batch=\d+\s+ns=(?<value>\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)(?=\s|$)/;

// File name like results-6000.3.16f1-playmode.xml -> { version, mode }.
const RESULT_FILE_RE = /^results-(?<version>.+?)-(?<mode>editmode|playmode)\.xml$/i;

function parseArgs(argv) {
  const options = {
    inputs: [],
    unityVersion: null,
    testMode: null,
    output: null,
    selfTest: false,
    help: false
  };
  for (let index = 2; index < argv.length; index++) {
    const arg = argv[index];
    switch (arg) {
      case "--unity-version":
        options.unityVersion = requireValue(argv, ++index, arg);
        break;
      case "--test-mode":
        options.testMode = requireValue(argv, ++index, arg);
        break;
      case "--output":
        options.output = requireValue(argv, ++index, arg);
        break;
      case "--self-test":
        options.selfTest = true;
        break;
      case "--help":
      case "-h":
        options.help = true;
        break;
      default:
        if (arg.startsWith("--")) {
          throw new Error(`Unknown argument: ${arg}`);
        }
        options.inputs.push(arg);
        break;
    }
  }
  return options;
}

function requireValue(argv, index, flag) {
  const value = argv[index];
  if (value === undefined || value.startsWith("--")) {
    throw new Error(`${flag} requires a value.`);
  }
  return value;
}

function usage() {
  return [
    "Usage: node scripts/unity/lib/extract-perf-metrics.js <results.xml> [<results2.xml> ...] \\",
    "         [--unity-version <v>] [--test-mode <m>] [--output <path>]",
    "       node scripts/unity/lib/extract-perf-metrics.js --self-test",
    "",
    "Parses NUnit3 results.xml emitted by the Unity Benchmarks job and prints a",
    "normalized JSON array of perf metrics to stdout (or --output)."
  ].join("\n");
}

// --- XML helpers -----------------------------------------------------------
// Intentionally NOT a full XML parser. We only need <test-case> elements, their
// `fullname`/`name` attributes, their <output> CDATA, and any perf-result
// <property> values. A targeted scan keeps this dependency-free and resilient to
// the (large, deeply nested) Unity NUnit output.

function decodeXmlEntities(text) {
  return (
    text
      .replace(/&lt;/g, "<")
      .replace(/&gt;/g, ">")
      .replace(/&quot;/g, '"')
      .replace(/&apos;/g, "'")
      .replace(/&#x([0-9a-fA-F]+);/g, (_, hex) => String.fromCodePoint(parseInt(hex, 16)))
      .replace(/&#(\d+);/g, (_, dec) => String.fromCodePoint(parseInt(dec, 10)))
      // Ampersand last so we do not double-decode the entities above.
      .replace(/&amp;/g, "&")
  );
}

// Extract the value of an attribute from a tag's attribute string.
function readAttr(attrText, name) {
  const re = new RegExp(`\\b${name}\\s*=\\s*"([^"]*)"`);
  const match = attrText.match(re);
  return match ? decodeXmlEntities(match[1]) : null;
}

// Walk every <test-case ...> ... </test-case> (or self-closing) element and
// hand the caller its attribute string + inner body (empty for self-closing).
function forEachTestCase(xml, callback) {
  const openRe = /<test-case\b([^>]*?)(\/?)>/g;
  let match;
  while ((match = openRe.exec(xml)) !== null) {
    const attrText = match[1];
    const selfClosing = match[2] === "/";
    if (selfClosing) {
      callback(attrText, "");
      continue;
    }
    // Find the matching close tag. test-case elements are not nested in NUnit3
    // output (a test-case has no child test-cases), so the next </test-case>
    // is ours.
    const closeIndex = xml.indexOf("</test-case>", openRe.lastIndex);
    const body = closeIndex === -1 ? "" : xml.slice(openRe.lastIndex, closeIndex);
    callback(attrText, body);
    if (closeIndex !== -1) {
      openRe.lastIndex = closeIndex + "</test-case>".length;
    }
  }
}

// Pull every <output>...</output> text from a test-case body, preferring CDATA
// but also handling entity-encoded output.
function readOutputs(body) {
  const outputs = [];
  const re = /<output\b[^>]*>([\s\S]*?)<\/output>/g;
  let match;
  while ((match = re.exec(body)) !== null) {
    outputs.push(extractCdataOrText(match[1]));
  }
  return outputs;
}

function extractCdataOrText(inner) {
  const cdata = inner.match(/<!\[CDATA\[([\s\S]*?)\]\]>/);
  if (cdata) {
    return cdata[1];
  }
  return decodeXmlEntities(inner);
}

// --- Markdown table parsing ------------------------------------------------

// Recognize a GitHub-flavored markdown divider row: every cell is dashes with
// optional leading/trailing colon for alignment, e.g. "---", ":--", "--:".
function isDividerRow(cells) {
  return cells.length > 0 && cells.every((cell) => /^:?-{1,}:?$/.test(cell.trim()));
}

// Split a pipe-delimited markdown row into trimmed cells, dropping the leading
// and trailing empties produced by the bounding pipes.
function splitRow(line) {
  const trimmed = line.trim();
  if (!trimmed.startsWith("|")) {
    return null;
  }
  const parts = trimmed.split("|");
  // Drop first/last (empty from bounding pipes).
  parts.shift();
  parts.pop();
  return parts.map((cell) => cell.trim());
}

function splitDataRow(line) {
  const markdown = splitRow(line);
  if (markdown) {
    return markdown;
  }
  const row = line.trim().match(/^<tr\b[^>]*>([\s\S]*?)<\/tr>$/i);
  if (!row) {
    return null;
  }
  const cells = [...row[1].matchAll(/<td\b[^>]*>([\s\S]*?)<\/td>/gi)];
  return cells.length === 0
    ? null
    : cells.map((cell) => decodeXmlEntities(cell[1].replace(/<[^>]*>/g, "")).trim());
}

// Parse a unit out of a column header. "Optimized ProtoEquals (ms)" -> "ms";
// "Size (bytes)" -> "bytes"; "Speedup" -> null.
const HEADER_UNIT = /\((ns|us|µs|ms|s|sec|bytes?|b|kb|mb|gb|ops\/s|%|ms,\s*KB)\)\s*$/i;
function unitFromHeader(header) {
  const match = header.match(HEADER_UNIT);
  if (match) {
    return match[1];
  }
  return /\bOps\/s$/i.test(header) ? "ops/s" : null;
}

// Strip the trailing "(...)" unit annotation from a header to get a clean label.
function headerLabel(header) {
  return header.replace(HEADER_UNIT, "").trim();
}

// Parse the leading numeric value out of a markdown cell. Handles thousands
// separators, decimals, sign, and trailing annotations like "x" (speedup),
// "(0.003s)" (SpatialTree construction) or "B"/"ms" suffixes.
// Returns { value, suffixUnit } or null when there is no number.
function parseCell(cell) {
  const text = cell.trim();
  if (text === "" || text === "-" || /^n\/?a$/i.test(text)) {
    return null;
  }
  const numMatch = text.match(/^([-+]?\d[\d,]*(?:\.\d+)?)(.*)$/);
  if (!numMatch) {
    return null;
  }
  const value = Number.parseFloat(numMatch[1].replace(/,/g, ""));
  if (!Number.isFinite(value)) {
    return null;
  }
  // A trailing inline unit on the value itself, e.g. "12.3ms" or "1,024 B".
  const rest = numMatch[2].trim();
  let suffixUnit = null;
  const suffixMatch = rest.match(/^([a-zµ%]+)\b/i);
  if (suffixMatch && !/^x$/i.test(suffixMatch[1])) {
    // "x" denotes a speedup ratio (e.g. "3.75x"), which is dimensionless.
    suffixUnit = suffixMatch[1];
  }
  return { value, suffixUnit };
}

// Given the lines of one test's output, find markdown tables and emit metrics.
function metricsFromMarkdownTables(lines, context, consumedLineSet) {
  const metrics = [];
  let section = null;
  for (let i = 0; i + 1 < lines.length; i++) {
    if (/^.+ Benchmarks? - .+$/.test(lines[i].trim())) {
      section = lines[i].trim();
      continue;
    }
    const headerCells = splitRow(lines[i]);
    if (!headerCells) {
      continue;
    }
    const dividerCells = splitRow(lines[i + 1]);
    if (!dividerCells || !isDividerRow(dividerCells)) {
      continue;
    }
    if (headerCells.length < 2) {
      continue;
    }
    consumedLineSet.add(i);
    consumedLineSet.add(i + 1);

    // First column is the row label; the rest are metric columns.
    for (let r = i + 2; r < lines.length; r++) {
      if (lines[r].startsWith("WPROTO_WARM_SAMPLES ")) {
        consumedLineSet.add(r);
        continue;
      }
      const rowCells = splitDataRow(lines[r]);
      if (!rowCells || isDividerRow(rowCells)) {
        break; // table ended
      }
      consumedLineSet.add(r);
      const rowLabel = rowCells[0] || `row${r}`;
      for (let c = 1; c < headerCells.length && c < rowCells.length; c++) {
        const header = headerCells[c];
        const columnLabel = headerLabel(header);
        const sampleGroup = section
          ? `${section} / ${headerCells[0]} / ${rowLabel} / ${columnLabel}`
          : `${rowLabel} / ${columnLabel}`;
        const rate = section && /^SpatialTree[23]D Benchmarks - /.test(section);
        const units = unitFromHeader(header)?.split(/,\s*/) ?? [rate ? "ops/s" : null];
        const values = units.length === 1 ? [rowCells[c]] : rowCells[c].split(/,\s+/);
        if (values.length !== units.length) {
          continue;
        }
        for (const [index, value] of values.entries()) {
          const parsed = parseCell(value);
          if (parsed) {
            metrics.push(
              makeMetric(context, sampleGroup, units[index] || parsed.suffixUnit, parsed.value)
            );
          }
        }
      }
    }
  }
  return metrics;
}

// Free-form "label ... <number> <unit>" lines not already consumed by a table.
function metricsFromTimingLines(lines, context, consumedLineSet) {
  const metrics = [];
  for (let i = 0; i < lines.length; i++) {
    if (consumedLineSet.has(i)) {
      continue;
    }
    const line = lines[i].trim();
    if (
      line.startsWith("|") ||
      line.startsWith("<") ||
      line.startsWith("[uh-test-stream]") ||
      line.startsWith("WPROTO_CLOCK_CONTROL ")
    ) {
      continue;
    }
    const sample = /^\S+-sample\s/.test(line);
    const match = line.match(sample ? SAMPLE_LINE_RE : TIMING_LINE_RE);
    if (!match || !match.groups) {
      continue;
    }
    const label = match.groups.label.trim();
    const value = Number.parseFloat(match.groups.value.replace(/,/g, ""));
    if (!Number.isFinite(value) || label === "") {
      continue;
    }
    metrics.push(
      makeMetric(context, label, sample ? "ns" : normalizeUnit(match.groups.unit), value)
    );
  }
  return metrics;
}

function normalizeUnit(unit) {
  if (!unit) {
    return null;
  }
  const lower = unit.toLowerCase();
  return lower === "µs" ? "us" : lower;
}

function makeMetric(context, sampleGroup, unit, median, extras = {}) {
  return {
    test: context.test,
    sampleGroup,
    unit: unit || null,
    median,
    min: extras.min ?? null,
    max: extras.max ?? null,
    stddev: extras.stddev ?? null,
    sampleCount: extras.sampleCount ?? null,
    unityVersion: context.unityVersion ?? null,
    testMode: context.testMode ?? null
  };
}

// --- Unity SampleGroup property fallback (dormant today, future-proof) -------
// If com.unity.test-framework.performance is ever adopted, parse its JSON blob.
function metricsFromPerfProperties(body, context) {
  const metrics = [];
  const propRe = /<property\b([^>]*)\/?>/g;
  let match;
  while ((match = propRe.exec(body)) !== null) {
    const attrText = match[1];
    const name = readAttr(attrText, "name");
    if (
      name !== "performanceTestResults" &&
      name !== "performanceData" &&
      name !== "PerformanceTestResults"
    ) {
      continue;
    }
    const value = readAttr(attrText, "value");
    if (!value) {
      continue;
    }
    let parsed;
    try {
      parsed = JSON.parse(value);
    } catch {
      continue;
    }
    const groups = collectSampleGroups(parsed);
    for (const group of groups) {
      metrics.push(
        makeMetric(context, group.name, group.unit, group.median, {
          min: group.min,
          max: group.max,
          stddev: group.stddev,
          sampleCount: group.sampleCount
        })
      );
    }
  }
  return metrics;
}

// Normalize Unity's SampleGroup JSON (property casing varies across versions).
function collectSampleGroups(parsed) {
  const out = [];
  const sampleGroups = parsed && (parsed.SampleGroups || parsed.sampleGroups);
  if (!Array.isArray(sampleGroups)) {
    return out;
  }
  for (const group of sampleGroups) {
    const definition = group.Definition || group.definition || {};
    const name = definition.Name || definition.name || group.Name || group.name || "Unknown";
    const unit = definition.SampleUnit || definition.sampleUnit || group.Unit || group.unit || null;
    out.push({
      name,
      unit: typeof unit === "string" ? unit : unitEnumToString(unit),
      median: numOrNull(group.Median ?? group.median),
      min: numOrNull(group.Min ?? group.min),
      max: numOrNull(group.Max ?? group.max),
      stddev: numOrNull(group.StandardDeviation ?? group.standardDeviation),
      sampleCount: numOrNull(
        group.SampleCount ?? group.sampleCount ?? (group.Samples ? group.Samples.length : null)
      )
    });
  }
  return out;
}

function unitEnumToString(value) {
  // Unity's SampleUnit enum: 0=Nanosecond,1=Microsecond,2=Millisecond,3=Second,
  // 4=Byte,5=Kilobyte,6=Megabyte,7=Gigabyte,8=Undefined.
  const map = ["ns", "us", "ms", "s", "b", "kb", "mb", "gb", null];
  return typeof value === "number" ? (map[value] ?? null) : null;
}

function numOrNull(value) {
  if (value == null) {
    return null;
  }
  const num = Number(value);
  return Number.isFinite(num) ? num : null;
}

// --- Top-level extraction --------------------------------------------------

function inferFromFileName(filePath) {
  const base = path.basename(filePath);
  const match = base.match(RESULT_FILE_RE);
  if (!match || !match.groups) {
    return { unityVersion: null, testMode: null };
  }
  return {
    unityVersion: match.groups.version,
    testMode: match.groups.mode.toLowerCase()
  };
}

function extractFromXml(xml, defaults) {
  const metrics = [];
  forEachTestCase(xml, (attrText, body) => {
    if (readAttr(attrText, "result") !== "Passed") {
      return;
    }
    const test = readAttr(attrText, "fullname") || readAttr(attrText, "name") || "Unknown";
    const context = {
      test,
      unityVersion: defaults.unityVersion,
      testMode: defaults.testMode
    };

    // 1) Unity SampleGroup properties (future-proof; usually empty today).
    const propMetrics = metricsFromPerfProperties(body, context);
    metrics.push(...propMetrics);

    // 2) Captured Debug.Log output -> markdown tables + timing lines.
    const outputs = readOutputs(body);
    for (const output of outputs) {
      const lines = output.split(/\r?\n/);
      const consumed = new Set();
      metrics.push(...metricsFromMarkdownTables(lines, context, consumed));
      metrics.push(...metricsFromTimingLines(lines, context, consumed));
    }
  });
  return metrics;
}

function extractFromFiles(inputs, flagDefaults) {
  const all = [];
  for (const input of inputs) {
    if (!fs.existsSync(input)) {
      throw new Error(`Input file not found: ${input}`);
    }
    const inferred = inferFromFileName(input);
    const defaults = {
      unityVersion: flagDefaults.unityVersion ?? inferred.unityVersion,
      testMode: flagDefaults.testMode ?? inferred.testMode
    };
    const xml = fs.readFileSync(input, "utf8");
    all.push(...extractFromXml(xml, defaults));
  }
  return all;
}

function main(argv = process.argv) {
  const options = parseArgs(argv);
  if (options.help) {
    process.stdout.write(`${usage()}\n`);
    return 0;
  }
  if (options.selfTest) {
    return runSelfTest();
  }
  if (options.inputs.length === 0) {
    process.stderr.write(`No input files provided.\n\n${usage()}\n`);
    return 2;
  }
  const metrics = extractFromFiles(options.inputs, {
    unityVersion: options.unityVersion,
    testMode: options.testMode
  });
  const json = JSON.stringify(metrics, null, 2);
  if (options.output) {
    fs.writeFileSync(options.output, `${json}\n`, "utf8");
  } else {
    process.stdout.write(`${json}\n`);
  }
  return 0;
}

// --- Self-test -------------------------------------------------------------

function assert(condition, message) {
  if (!condition) {
    throw new Error(`Self-test failed: ${message}`);
  }
}

function findMetric(metrics, sampleGroup) {
  return metrics.find((m) => m.sampleGroup === sampleGroup);
}

function runSelfTest() {
  // Tiny inline fixture modeled on the REAL ProtoEquals/ProtoSerialization
  // tables plus a SpatialTree-style "value (0.003s)" cell and a free-form
  // timing line, all inside <output> CDATA exactly as Unity/NUnit3 emit them.
  const fixture = [
    '<?xml version="1.0" encoding="utf-8"?>',
    '<test-run id="2" total="2" passed="2" failed="0">',
    '  <test-suite type="Assembly" name="Perf">',
    '    <test-case fullname="Perf.ProtoEquals.Compare" name="Compare" result="Passed">',
    "      <output><![CDATA[",
    "| Payload | Optimized ProtoEquals (ms) | Classic ProtoEquals (ms) | Speedup |",
    "| ------- | -------------------------:| ------------------------:| -------:|",
    "| Small   |                        12 |                       45 |   3.75x |",
    "| Large   |                     1,200 |                    4,500 |   3.75x |",
    "]]></output>",
    "    </test-case>",
    '    <test-case fullname="Perf.Spatial.Benchmark" name="Benchmark" result="Passed">',
    "      <output><![CDATA[",
    "SpatialTree2D Benchmarks - Tiny",
    "| Construction | RTree | Quadtree |",
    "| ---          | ---   | ---      |",
    "| Build        | 12,345 (0.003s) | 9,000 (0.004s) |",
    "Sort took 12.34 ms",
    "]]></output>",
    "    </test-case>",
    "  </test-suite>",
    "</test-run>"
  ].join("\n");

  const metrics = extractFromXml(fixture, { unityVersion: "6000.3.16f1", testMode: "playmode" });

  // ProtoEquals table: 2 rows x 3 numeric columns = 6 metrics
  // (Speedup "3.75x" is numeric too -> 6, not 4).
  const optSmall = findMetric(metrics, "Small / Optimized ProtoEquals");
  assert(optSmall, "expected 'Small / Optimized ProtoEquals' metric");
  assert(optSmall.median === 12, `Small optimized median should be 12, got ${optSmall.median}`);
  assert(optSmall.unit === "ms", `Small optimized unit should be ms, got ${optSmall.unit}`);
  assert(
    optSmall.unityVersion === "6000.3.16f1" && optSmall.testMode === "playmode",
    "context (unityVersion/testMode) should propagate onto metrics"
  );
  assert(optSmall.test === "Perf.ProtoEquals.Compare", "test fullname should be captured");

  const classicLarge = findMetric(metrics, "Large / Classic ProtoEquals");
  assert(classicLarge && classicLarge.median === 4500, "thousands separators must be stripped");

  const speedup = findMetric(metrics, "Small / Speedup");
  assert(speedup && speedup.median === 3.75, "speedup 3.75x should parse to 3.75");
  assert(speedup.unit === null, "speedup ratio is dimensionless (unit null)");

  // SpatialTree cell "12,345 (0.003s)" -> value 12345, no unit from a bare
  // header "RTree" (the inline (0.003s) is an annotation, not the cell number).
  const build = findMetric(
    metrics,
    "SpatialTree2D Benchmarks - Tiny / Construction / Build / RTree"
  );
  assert(
    build && build.median === 12345,
    `Build/RTree should be 12345, got ${build && build.median}`
  );

  // Free-form timing line fallback.
  const sort = findMetric(metrics, "Sort took");
  assert(
    sort && sort.median === 12.34 && sort.unit === "ms",
    "free-form 'Sort took 12.34 ms' must parse"
  );

  const samples = extractFromXml(
    [
      '<test-case fullname="Samples" result="Passed"><output><![CDATA[',
      "[uh-test-stream] Passed Samples (0.27s)",
      "WPROTO_CLOCK_CONTROL requested=20ms measured=20.4559ms frequency=10000000",
      "intmap-clear-sample hint=64 round=0 batch=1048576 ns=43.663787841796875",
      "relational-child-sample round=1 batch=4096 ns=4238.159 unity=6000.6.0f1",
      "invalid-sample round=2 batch=1000 ns=missing",
      "| Construction | Tree (Balanced) | Tree (Unbalanced) |",
      "| --- | --- | --- |",
      "| Build | 123 | 456 |",
      "]]></output></test-case>",
      ...["Failed", "Skipped", "Inconclusive"].map(
        (result) => `<test-case result="${result}"><output>Sort took 8 ms</output></test-case>`
      )
    ].join("\n"),
    { unityVersion: "6000.6.0f1", testMode: "playmode" }
  );
  assert(samples.length === 4, "only passed measurements belong in benchmark results");
  assert(
    findMetric(samples, "intmap-clear-sample hint=64 round=0")?.median === 43.663787841796875 &&
      findMetric(samples, "relational-child-sample round=1")?.median === 4238.159,
    "sample durations must come from ns, not batch size"
  );
  assert(
    findMetric(samples, "Build / Tree (Balanced)")?.unit === null &&
      findMetric(samples, "Build / Tree (Unbalanced)")?.median === 456,
    "tree construction variants identify distinct columns, not units"
  );

  const mixed = extractFromXml(
    [
      '<test-case fullname="Warm" result="Passed"><output><![CDATA[',
      "| Payload | Serialize (ns) | Size (bytes) |",
      "| --- | --- | --- |",
      "WPROTO_WARM_SAMPLES Serialize Small {}",
      "| Small | 375.44 | 12 |",
      "WPROTO_WARM_SAMPLES Serialize Large {}",
      "| Large | 5533.36 | 8877 |",
      "",
      "| Scenario | Relational Ops/s |",
      "| --- | --- |",
      "| Assignment | 565,673 |",
      "",
      "| Payload | Classic (ms, KB) |",
      "| --- | --- |",
      "| Small | 1,225, 1,300 |",
      "Round 1: 90us = 100 ops",
      "invalid-sample round=2 batch=1000 ns=missing someTime=8ms",
      "]]></output></test-case>"
    ].join("\n"),
    { unityVersion: "6000.6.0f1", testMode: "playmode" }
  );
  assert(
    findMetric(mixed, "Small / Serialize")?.median === 375.44 &&
      findMetric(mixed, "Large / Size")?.median === 8877,
    "recorded warm samples between rows must not truncate the table"
  );
  assert(
    build.unit === "ops/s" && findMetric(mixed, "Assignment / Relational Ops/s")?.unit === "ops/s",
    "construction and assignment throughput are rates"
  );
  assert(
    mixed.some((row) => row.unit === "ms" && row.median === 1225) &&
      mixed.some((row) => row.unit === "KB" && row.median === 1300),
    "combined cells carry separate time and memory readings"
  );
  assert(
    mixed.length === 8 && findMetric(mixed, "Round 1")?.median === 90,
    "ordinary timing lines must parse without inferring a duration from a malformed sample"
  );

  // No metric should be double-counted from the table via the timing-line path.
  const buildDupes = metrics.filter(
    (m) => m.sampleGroup === "SpatialTree2D Benchmarks - Tiny / Construction / Build / RTree"
  );
  assert(buildDupes.length === 1, "table cells must not be double-counted as timing lines");

  const repeatedTables = [
    '<test-case fullname="Perf.Sorting" result="Passed"><output><![CDATA[',
    "IList Sorting Benchmarks - Sorted",
    "| List Size | Ghost | Meteor |",
    "| --- | --- | --- |",
    '<tr><td align="left">100</td><td align="right">0.056 ms</td><td>n/a</td></tr>',
    "IList Sorting Benchmarks - Shuffled",
    "| List Size | Ghost | Meteor |",
    "| --- | --- | --- |",
    "<tr><td>100</td><td>0.007 ms</td><td>0.006 ms</td></tr>",
    "SpatialTree2D Benchmarks - 1,000 entries",
    "| Elements In Range | RTree |",
    "| --- | --- |",
    "| Full | 70 |",
    "| Get Elements In Bounds | RTree |",
    "| --- | --- |",
    "| Full | 220 |",
    "SpatialTree2D Benchmarks - 100 entries",
    "| Elements In Range | RTree |",
    "| --- | --- |",
    "| Full | 700 |",
    "]]></output></test-case>"
  ].join("\n");
  const scoped = extractFromXml(repeatedTables, {
    unityVersion: "6000.6.0f1",
    testMode: "playmode"
  });
  assert(scoped.length === 6, "every measured HTML and Markdown cell must be retained once");
  assert(
    new Set(scoped.map((metric) => metric.sampleGroup)).size === 6,
    "dataset and operation identities must remain distinct"
  );
  const sorted = findMetric(scoped, "IList Sorting Benchmarks - Sorted / List Size / 100 / Ghost");
  assert(
    sorted && sorted.median === 0.056 && sorted.unit === "ms",
    "HTML cells retain their measured value and unit"
  );
  assert(
    scoped.every((metric) => !metric.sampleGroup.includes("<td")),
    "HTML rows must not become free-form timing labels"
  );

  // File-name inference.
  const inferred = inferFromFileName("results-2022.3.45f1-editmode.xml");
  assert(
    inferred.unityVersion === "2022.3.45f1" && inferred.testMode === "editmode",
    "file-name inference should parse version + mode"
  );

  // Unity SampleGroup JSON fallback path.
  const perfJson = JSON.stringify({
    SampleGroups: [
      {
        Definition: { Name: "Time", SampleUnit: 2 },
        Median: 1.5,
        Min: 1.0,
        Max: 2.0,
        StandardDeviation: 0.25,
        SampleCount: 9
      },
      { Name: "No count", Median: 0 },
      { name: "Missing timing", median: null, sampleCount: 0 }
    ]
  }).replace(/"/g, "&quot;");
  const perfXml = [
    '<test-run id="2">',
    '  <test-case fullname="Perf.Unity.Measured" name="Measured" result="Passed">',
    "    <properties>",
    `      <property name="performanceTestResults" value="${perfJson}" />`,
    "    </properties>",
    "  </test-case>",
    "</test-run>"
  ].join("\n");
  const perfMetrics = extractFromXml(perfXml, { unityVersion: null, testMode: null });
  const measured = findMetric(perfMetrics, "Time");
  assert(measured, "Unity SampleGroup JSON should yield a 'Time' metric");
  assert(measured.median === 1.5 && measured.unit === "ms", "SampleGroup median/unit");
  assert(
    measured.min === 1.0 &&
      measured.max === 2.0 &&
      measured.stddev === 0.25 &&
      measured.sampleCount === 9,
    "SampleGroup min/max/stddev/sampleCount must populate"
  );
  const uncounted = findMetric(perfMetrics, "No count");
  const missing = findMetric(perfMetrics, "Missing timing");
  assert(
    uncounted?.sampleCount === null && uncounted.median === 0,
    "Omitted sample counts must stay unknown even for a measured zero"
  );
  assert(
    missing?.median === null && missing.sampleCount === 0,
    "A null median must stay missing and an explicit zero count must reach validation"
  );

  process.stdout.write(
    `extract-perf-metrics self-test passed (${metrics.length + samples.length + mixed.length + scoped.length + perfMetrics.length} metrics across fixtures).\n`
  );
  return 0;
}

if (require.main === module) {
  try {
    process.exitCode = main();
  } catch (error) {
    process.stderr.write(`${error.message}\n`);
    process.exitCode = 1;
  }
}

module.exports = {
  extractFromXml,
  extractFromFiles,
  inferFromFileName,
  parseCell,
  unitFromHeader,
  headerLabel,
  isDividerRow,
  splitRow,
  splitDataRow,
  metricsFromMarkdownTables,
  metricsFromTimingLines,
  collectSampleGroups,
  TIMING_LINE_RE
};
