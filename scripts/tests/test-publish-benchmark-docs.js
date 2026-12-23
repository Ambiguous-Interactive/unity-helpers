"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { test } = require("node:test");
const { execFileSync, spawnSync } = require("node:child_process");
const yaml = require("yaml");
const {
  openBenchmarkResultsPr,
  assembleBenchmarkResults
} = require("../unity/lib/benchmark-publication.js");
const { publish, START, END } = require("../unity/lib/publish-benchmark-docs.js");
const { run, requireCompleteBaseline } = require("../unity/lib/render-perf-deltas.js");

const workflowSource = fs.readFileSync(
  path.join(__dirname, "../../.github/workflows/unity-benchmarks.yml"),
  "utf8"
);
const workflow = yaml.parse(workflowSource);
const publisher = workflow.jobs["commit-perf-results"];
const step = (name) => publisher.steps.find((entry) => entry.name === name);
const file = "results-6000.6.0f1-playmode.xml";
const metric = {
  test: "Fixture.Benchmark",
  sampleGroup: "Small / Time",
  unit: "ms",
  median: 1.23456789,
  unityVersion: "6000.6.0f1",
  testMode: "playmode",
  sampleCount: null
};
const provenance = {
  commit: "a".repeat(40),
  runUrl: "https://github.com/wallstop/unity-helpers/actions/runs/123",
  runAttempt: "2",
  ref: "main",
  generatedAt: "2026-09-30T12:00:00.000Z"
};

function fixture(context) {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "benchmark-docs-test-"));
  context.after(() => fs.rmSync(directory, { recursive: true, force: true }));
  const document = path.join(directory, "guide.md");
  const original = `# Guide\n\nHistorical results stay intact.\n\n${START}\n\nLast good measured report.\n\n${END}\n\nAcceptance policy stays intact.\n`;
  fs.writeFileSync(document, original);
  return {
    directory,
    original,
    document,
    decision: {
      complete: true,
      invalidSuccessfulMatrix: false,
      expectedFiles: [file],
      actualFiles: [file]
    },
    metrics: [metric],
    provenance
  };
}

test("complete measurements publish all values with provenance while baseline remains unseeded", (context) => {
  const input = fixture(context);
  const baseline = path.join(input.directory, "baseline.json");
  const current = path.join(input.directory, "current.json");
  fs.writeFileSync(baseline, '{"metrics":[]}\n');
  fs.writeFileSync(current, JSON.stringify(input.metrics));
  const comparison = run({ current, baseline });
  assert.equal(comparison.meta.noBaseline, true);
  assert.doesNotThrow(() => requireCompleteBaseline(comparison));
  assert.equal(publish(input).metricCount, 1);
  const result = fs.readFileSync(input.document, "utf8");
  for (const text of [
    "1.23456789 ms",
    provenance.commit,
    provenance.runUrl,
    "attempt 2",
    "6000.6.0f1",
    "playmode",
    "| No sample count in summary |",
    "Check the linked NUnit XML for any raw samples.",
    "complete NUnit results",
    "editor exit warnings",
    "Historical results stay intact.",
    "Acceptance policy stays intact.",
    "https://github.com/wallstop/unity-helpers/blob/main/perf-results/" + file
  ]) {
    assert.ok(result.includes(text), text);
  }
  assert.doesNotMatch(result, /single aggregate|distribution unavailable/i);
  assert.equal(fs.readFileSync(baseline, "utf8"), '{"metrics":[]}\n');
});

test("a measured regression publishes current documentation without promoting the seeded baseline", (context) => {
  const input = fixture(context);
  const baseline = path.join(input.directory, "baseline.json");
  const current = path.join(input.directory, "current.json");
  const baselineBytes = JSON.stringify({ metrics: [{ ...metric, median: 0.5 }] });
  fs.writeFileSync(baseline, baselineBytes);
  fs.writeFileSync(current, JSON.stringify(input.metrics));
  const comparison = run({
    current,
    baseline,
    tolerance: 0.05,
    regressionThreshold: 0.1,
    stddevMultiplier: 1
  });
  requireCompleteBaseline(comparison);
  assert.equal(comparison.significant, true);
  assert.equal(publish(input).published, true);
  assert.ok(fs.readFileSync(input.document, "utf8").includes("1.23456789 ms"));
  assert.equal(fs.readFileSync(baseline, "utf8"), baselineBytes);
});

function copyWorkflowTools(directory) {
  for (const relative of [
    "python~/pyproject.toml",
    "python~/uv.lock",
    "ci/benchmark_results.py",
    "generate_meta.py",
    "cli_encoding.py",
    "unity/nunit_results.py",
    "unity/evaluate_perf_refresh.py",
    "unity/lib/extract-perf-metrics.js",
    "unity/lib/benchmark-publication.js",
    "unity/lib/render-perf-deltas.js"
  ]) {
    const target = path.join(directory, "scripts", relative);
    fs.mkdirSync(path.dirname(target), { recursive: true });
    fs.copyFileSync(path.join(__dirname, "..", relative), target);
  }
}

test("actual workflow comparison preserves published measurements when a seeded comparator is missing", (context) => {
  const input = fixture(context);
  const results = path.join(input.directory, "perf-results");
  fs.mkdirSync(results);
  const baseline = path.join(results, "baseline.json");
  const current = path.join(input.directory, "perf-current.json");
  const baselineBytes = JSON.stringify({
    metrics: [metric, { ...metric, sampleGroup: "Missing operation" }]
  });
  fs.writeFileSync(baseline, baselineBytes);
  fs.writeFileSync(current, JSON.stringify(input.metrics));
  fs.writeFileSync(path.join(results, "perf-deltas.md"), "Old comparison must disappear.");
  fs.writeFileSync(path.join(results, "perf-deltas.json"), "{}");
  for (const extension of ["json", "md"]) {
    fs.writeFileSync(path.join(results, `perf-deltas.${extension}.meta`), "Old metadata");
  }
  copyWorkflowTools(input.directory);
  assert.equal(publish(input).published, true);
  const published = fs.readFileSync(input.document, "utf8");
  const comparisonStep = step("Compute perf deltas vs baseline");
  assert.equal(comparisonStep["continue-on-error"], true);
  const comparison = spawnSync("bash", ["-c", comparisonStep.run], {
    cwd: input.directory,
    env: {
      ...process.env,
      RUNNER_TEMP: input.directory,
      GITHUB_OUTPUT: path.join(input.directory, "outputs")
    },
    encoding: "utf8"
  });
  assert.equal(comparison.status, 1, comparison.stdout + comparison.stderr);
  assert.match(comparison.stderr, /omit 1 baseline metric/);
  assert.equal(fs.readFileSync(input.document, "utf8"), published);
  assert.equal(fs.readFileSync(baseline, "utf8"), baselineBytes);
  assert.equal(fs.existsSync(current), false);
  assert.deepEqual(fs.readdirSync(results), ["baseline.json"]);
  const failureStep = step("Require valid benchmark comparison");
  assert.match(failureStep.if, /steps\.perf_deltas\.outcome == 'failure'/);
  assert.equal(spawnSync("bash", ["-c", failureStep.run], { cwd: input.directory }).status, 1);
});

for (const reason of ["failure", "missing result", "cancelled"]) {
  test(`incomplete ${reason} preserves last good document without requiring current metrics`, (context) => {
    const input = fixture(context);
    input.decision.complete = false;
    input.metrics = null;
    input.provenance = null;
    assert.equal(publish(input).published, false);
    assert.equal(fs.readFileSync(input.document, "utf8"), input.original);
  });
}

for (const [name, mutate] of [
  [
    "empty metric set",
    (input) => {
      input.metrics = [];
    }
  ],
  [
    "duplicate metric",
    (input) => {
      input.metrics = [metric, metric];
    }
  ],
  [
    "invalid measurement",
    (input) => {
      input.metrics = [{ ...metric, median: NaN }];
    }
  ],
  [
    "scope mismatch",
    (input) => {
      input.metrics = [{ ...metric, testMode: "editmode" }];
    }
  ],
  [
    "missing matrix member",
    (input) => {
      input.decision.expectedFiles.push("results-2022.3.0f1-playmode.xml");
    }
  ],
  [
    "unexpected matrix member",
    (input) => {
      input.decision.actualFiles.push("results-2022.3.0f1-playmode.xml");
    }
  ],
  [
    "duplicate matrix identity",
    (input) => {
      input.decision.expectedFiles.push(file);
      input.decision.actualFiles.push(file);
    }
  ],
  [
    "invalid provenance",
    (input) => {
      input.provenance = { ...provenance, commit: "unknown" };
    }
  ],
  [
    "invalid sample count",
    (input) => {
      input.metrics = [{ ...metric, sampleCount: -1 }];
    }
  ],
  [
    "unordered document markers",
    (input) => {
      fs.writeFileSync(input.document, END + START);
      input.original = END + START;
    }
  ]
]) {
  test(`${name} refuses publication and preserves previous documentation`, (context) => {
    const input = fixture(context);
    mutate(input);
    assert.throws(() => publish(input));
    assert.equal(fs.readFileSync(input.document, "utf8"), input.original);
  });
}

test("measurement labels use only the sample counts in the summary", (context) => {
  const input = fixture(context);
  input.metrics = [
    { ...metric, sampleGroup: "Duration", sampleCount: undefined },
    { ...metric, sampleGroup: "Latency", sampleCount: 1 },
    { ...metric, sampleGroup: "Throughput", sampleCount: 32 }
  ];
  publish(input);
  const result = fs.readFileSync(input.document, "utf8");
  assert.match(result, /\| Duration .*\| No sample count in summary +\|/);
  assert.match(result, /\| Latency .*\| Reported median of 1 sample +\|/);
  assert.match(result, /\| Throughput .*\| Reported median of 32 samples +\|/);
});

test("reported distributions and literal labels do not invent aggregates or inject Markdown", (context) => {
  const input = fixture(context);
  input.metrics = [{ ...metric, sampleCount: 32, sampleGroup: "A|B <tag>\n# Heading" }];
  publish(input);
  const result = fs.readFileSync(input.document, "utf8");
  assert.ok(result.includes("Reported median of 32 samples"));
  assert.ok(result.includes("A\\|B &lt;tag&gt; \\# Heading"));
  assert.ok(!result.includes("<tag>"));
});

test("generated documentation with literal raw labels stays oxfmt clean and limits spell suppression to the table", (context) => {
  const input = fixture(context);
  const guide = path.join(
    __dirname,
    "../../Tests/PerformanceEvidence/baseline-tests-performance.md"
  );
  fs.copyFileSync(guide, input.document);
  input.metrics = [
    { ...metric, test: "Benchmark([edge]|<value>)", sampleGroup: "A|B <tag>\n# Heading" }
  ];
  publish(input);
  const content = fs.readFileSync(input.document, "utf8");
  const formatter = path.join(__dirname, "../../node_modules/oxfmt/bin/oxfmt");
  const formatted = spawnSync(process.execPath, [formatter, "--stdin-filepath", guide], {
    input: content,
    encoding: "utf8"
  });
  assert.equal(formatted.status, 0, formatted.stderr);
  assert.equal(content, formatted.stdout);
  const disable = content.indexOf("<!-- cspell:disable -->");
  const table = content.indexOf("| Test ", disable);
  const enable = content.indexOf("<!-- cspell:enable -->", table);
  assert.ok(disable > content.indexOf("Raw NUnit evidence:"));
  assert.ok(disable < table && table < enable);
  assert.ok(enable < content.indexOf(END));
});

for (const ref of ["main", "benchmark/manual-results"]) {
  test(`raw evidence resolves the publication repository and ref ${ref}, not the measured candidate SHA`, (context) => {
    const input = fixture(context);
    input.provenance = {
      ...provenance,
      ref,
      runUrl: "https://github.com/Ambiguous-Interactive/unity-helpers/actions/runs/123"
    };
    publish(input);
    const content = fs.readFileSync(input.document, "utf8");
    const link =
      "https://github.com/Ambiguous-Interactive/unity-helpers/blob/" +
      encodeURIComponent(ref) +
      "/perf-results/" +
      file;
    assert.ok(content.includes(link));
    assert.ok(!content.includes("/blob/" + provenance.commit));
    assert.ok(!content.includes("](../../perf-results/"));
  });
}

test("publication links encode Markdown delimiters in branch refs and raw evidence filenames", (context) => {
  const input = fixture(context);
  const evidence = "results-6000.6.0f1+build(1)-playmode.xml";
  input.provenance = { ...provenance, ref: "benchmark/results(weekly)" };
  input.decision.expectedFiles = [evidence];
  input.decision.actualFiles = [evidence];
  input.metrics = [{ ...metric, unityVersion: "6000.6.0f1+build(1)" }];
  publish(input);
  const content = fs.readFileSync(input.document, "utf8");
  assert.ok(
    content.includes(
      // cspell:disable-next-line
      "/blob/benchmark%2Fresults%28weekly%29/perf-results/results-6000.6.0f1%2Bbuild%281%29-playmode.xml"
    )
  );
});

test("publication requires a safe explicit ref and preserves documentation when it is absent", (context) => {
  for (const ref of [undefined, "", "bad\nref"]) {
    const input = fixture(context);
    input.provenance = { ...provenance, ref };
    assert.throws(() => publish(input), /publication ref/);
    assert.equal(fs.readFileSync(input.document, "utf8"), input.original);
  }
});

test("current guide and representative generated report have no repository asset links outside the performance evidence folder", (context) => {
  const input = fixture(context);
  const guide = path.join(
    __dirname,
    "../../Tests/PerformanceEvidence/baseline-tests-performance.md"
  );
  fs.copyFileSync(guide, input.document);
  publish(input);
  const content = fs.readFileSync(input.document, "utf8");
  for (const link of content.matchAll(/\]\(([^)]+)\)/g)) {
    const destination = link[1];
    if (/^https?:\/\//.test(destination) || destination.startsWith("#")) {
      continue;
    }
    const resolved = path.resolve(path.dirname(guide), destination.split("#")[0]);
    const evidenceRoot = path.resolve(__dirname, "../../Tests/PerformanceEvidence") + path.sep;
    assert.ok(resolved.startsWith(evidenceRoot), destination);
    assert.ok(fs.existsSync(resolved), destination);
  }
  assert.ok(
    content.includes(
      "https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/perf-results/baseline.json"
    )
  );
});

test("only protected canonical main can publish a complete successful benchmark", () => {
  const resolve = workflow.jobs["matrix-config"].steps.find((entry) => entry.id === "resolve");
  assert.ok(resolve.run.includes('echo "allow-baseline-refresh=${CAN_PUBLISH}"'));
  const token = step("Generate benchmark publisher token");
  const evaluate = (expression) =>
    new Function(
      "github",
      "aggregate",
      "complete",
      "return Boolean(" +
        expression
          .replace(/^\s*\$\{\{\s*|\s*\}\}\s*$/g, "")
          .replaceAll("needs.benchmarks-aggregate.result", "aggregate")
          .replaceAll("steps.assemble.outputs.complete-matrix", "complete") +
        ");"
    );
  const allow = evaluate(resolve.env.CAN_PUBLISH);
  const mint = evaluate(token.if);
  const main = {
    event_name: "workflow_dispatch",
    repository_id: "737391131",
    ref: "refs/heads/main",
    ref_protected: true
  };
  assert.equal(allow(main), true);
  assert.equal(mint(main, "success", "true"), true);
  for (const invalid of [
    { event_name: "schedule" },
    { event_name: "pull_request" },
    { repository_id: "1" },
    { ref: "refs/heads/feature" },
    { ref: "refs/tags/main" },
    { ref_protected: false },
    { ref_protected: undefined }
  ]) {
    const event = { ...main, ...invalid };
    assert.equal(allow(event), false);
    assert.equal(mint(event, "success", "true"), false);
  }
  for (const result of ["failure", "skipped", "cancelled", undefined]) {
    assert.equal(mint(main, result, "true"), false);
  }
  for (const complete of ["false", "", undefined]) {
    assert.equal(mint(main, "success", complete), false);
  }
});

test("the benchmark lock uses read-only permissions scoped to the measurement job", () => {
  assert.equal(workflow.permissions.actions, undefined);
  assert.deepEqual(workflow.jobs.benchmarks.permissions, { contents: "read", actions: "read" });
});

test("the benchmark lock looks up the assigned runner's job with the workflow token", () => {
  const locks = workflow.jobs.benchmarks.steps.filter((entry) =>
    entry.uses?.startsWith(
      "Ambiguous-Interactive/ambiguous-organization-build-lock/.github/actions/acquire-build-lock@"
    )
  );
  assert.equal(locks.length, 1);
  assert.equal(locks[0].id, "unity_lock");
  assert.equal(locks[0].with["runner-id"], "${{ runner.name }}");
  assert.equal(locks[0].with["github-token"], "${{ github.token }}");
});

test("workflow retains the reviewed files before requesting a narrowly scoped App token", () => {
  assert.deepEqual(Object.keys(workflow.on), ["workflow_dispatch"]);
  assert.deepEqual(publisher.permissions, { contents: "read" });
  assert.doesNotMatch(
    workflowSource,
    /git-auto-commit-action|\[skip ci\]|persist-credentials: true|git push/i
  );
  assert.equal(step("Checkout").with["persist-credentials"], false);
  const staged = workflow.jobs.benchmarks.steps.find(
    (entry) => entry.name === "Upload staged perf results"
  );
  assert.equal(staged.with["if-no-files-found"], "error");
  assert.equal(staged.with.path, "perf-staging/${{ needs.matrix-config.outputs.result-file }}");
  assert.equal(
    workflow.jobs["matrix-config"].outputs["result-file"],
    "${{ fromJSON(steps.resolve.outputs.expected-result-files)[0] }}"
  );
  // The organization's immutable editor and return gates forbid a licensed
  // workflow or job environment, including seemingly harmless result paths.
  assert.equal(workflow.env, undefined);
  assert.equal(workflow.jobs.benchmarks.env, undefined);
  const stage = workflow.jobs.benchmarks.steps.find((entry) => entry.id === "stage_perf_results");
  assert.equal(stage.env.BENCHMARK_RESULT_FILE, "${{ needs.matrix-config.outputs.result-file }}");
  assert.equal(publisher.env.BENCHMARK_RESULT_FILE, stage.env.BENCHMARK_RESULT_FILE);
  assert.equal(
    publisher.env.BENCHMARK_RUN_ATTEMPT,
    "${{ needs.benchmarks.outputs.measurement-attempt }}"
  );
  assert.equal(
    publisher.env.BENCHMARK_COMMIT,
    "${{ needs.benchmarks.outputs.measurement-commit }}"
  );
  assert.equal(
    publisher.env.STAGED_RESULTS_ID,
    "${{ needs.benchmarks.outputs.staged-results-id }}"
  );
  assert.equal(
    step("Download staged perf results").with["artifact-ids"],
    "${{ needs.benchmarks.outputs.staged-results-id }}"
  );
  const publish = step("Publish current benchmark measurements");
  assert.equal(publish.env.BENCHMARK_PUBLICATION_REF, "${{ github.ref_name }}");
  const command =
    "uv run --quiet --project scripts/python~ --locked --no-dev python scripts/ci/benchmark_results.py";
  assert.equal(stage.run, command + " stage");
  assert.equal(step("Assemble perf-results").run, command + " assemble");
  assert.equal(publish.run, command + " publish");
  assert.equal(step("Compute perf deltas vs baseline").run, command + " compare");
  const script = fs.readFileSync(path.join(__dirname, "../ci/benchmark_results.py"), "utf8");
  assert.match(script, /"publish-benchmark-docs\.js"/);
  assert.match(script, /"--ref",\s*os\.environ\["BENCHMARK_PUBLICATION_REF"\]/);
  const sync = step("Refresh benchmark tables from the assembled XML");
  const retain = step("Retain generated results for recovery");
  const compare = step("Compute perf deltas vs baseline");
  const token = step("Generate benchmark publisher token");
  const pull = step("Open benchmark results pull request");
  for (const gated of [publish, sync, compare]) {
    assert.equal(gated.if, "${{ steps.assemble.outputs.complete-matrix == 'true' }}");
  }
  assert.equal(
    retain.if,
    "${{ !cancelled() && steps.assemble.outputs.complete-matrix == 'true' }}"
  );
  assert.equal(publish.id, "publish_measurements");
  assert.equal(publish["continue-on-error"], undefined);
  assert.equal(sync.id, "sync_tables");
  assert.equal(sync.run, "npm run sync:benchmark-tables");
  assert.equal(sync["continue-on-error"], undefined);
  assert.equal(retain.with["if-no-files-found"], "error");
  assert.doesNotMatch(retain.with.path, /baseline\.json|perf-current|\*/);
  const stages = [
    step("Setup Node.js"),
    step("Setup Python tooling"),
    step("Assemble perf-results"),
    publish,
    sync,
    compare,
    retain,
    token,
    pull,
    step("Require valid benchmark comparison")
  ];
  let previous = -1;
  for (const stage of stages) {
    const index = publisher.steps.indexOf(stage);
    assert.ok(index > previous, stage?.name);
    previous = index;
  }
  const release = yaml.parse(
    fs.readFileSync(path.join(__dirname, "../../.github/workflows/release-prepare.yml"), "utf8")
  );
  const releaseToken = release.jobs.prepare.steps.find((entry) => entry.id === "app-token");
  assert.match(token.uses, /^actions\/create-github-app-token@[0-9a-f]{40}$/);
  assert.equal(token.uses, releaseToken.uses);
  assert.deepEqual(token.with, {
    "client-id": "${{ secrets.AUTO_COMMIT_APP_ID }}",
    "private-key": "${{ secrets.AUTO_COMMIT_APP_PRIVATE_KEY }}",
    "permission-contents": "write",
    "permission-pull-requests": "write"
  });
  assert.equal(pull.if, "${{ steps.app-token.outcome == 'success' }}");
  assert.equal(pull.with["github-token"], "${{ steps.app-token.outputs.token }}");
  assert.equal(pull.env.COMPARISON_OUTCOME, "${{ steps.perf_deltas.outcome }}");
  assert.match(pull.uses, /^actions\/github-script@[0-9a-f]{40}$/);
  assert.match(pull.with.script, /await openBenchmarkResultsPr\(\{ github, context \}\)/);
});

const evidence = [
  "perf-results/" + file,
  "perf-results/" + file + ".meta",
  "Tests/PerformanceEvidence/baseline-tests-performance.md",
  "docs/features/relational-components/relational-components.md"
];
const deltas = ["json", "md"].flatMap((extension) => [
  "perf-results/perf-deltas." + extension,
  "perf-results/perf-deltas." + extension + ".meta"
]);

function publicationFixture(t, trackedDeltas = true, previous = [file]) {
  const { directory: root, decision } = fixture(t);
  const write = (name, data) => {
    const target = path.join(root, name);
    fs.mkdirSync(path.dirname(target), { recursive: true });
    fs.writeFileSync(target, data);
  };
  const git = (...args) =>
    execFileSync("git", args, {
      cwd: root,
      encoding: "utf8",
      env: {
        PATH: process.env.PATH,
        HOME: root,
        SystemRoot: process.env.SystemRoot,
        GIT_CONFIG_NOSYSTEM: "1"
      }
    }).trim();
  git("init", "-q", "--initial-branch=main", "--template=");
  const baseline = "perf-results/baseline.json";
  const prior = previous.flatMap((name) => [
    "perf-results/" + name,
    "perf-results/" + name + ".meta"
  ]);
  for (const name of [baseline, ...prior, ...evidence.slice(2), ...(trackedDeltas ? deltas : [])]) {
    write(name, "old\n");
  }
  git("add", "--", "perf-results", "Tests", "docs");
  git("-c", "user.name=Tester", "-c", "user.email=test@example.org", "commit", "-qm", "Initial");
  for (const name of [...evidence.slice(2), ...deltas]) {
    write(name, "fresh\r\n");
  }
  write("perf-download/" + file, "fresh");
  write("perf-refresh-decision.json", JSON.stringify(decision));
  for (const excluded of [
    baseline,
    "perf-results/perf-current.json",
    "perf-results/unrelated.txt"
  ]) {
    write(excluded, "Do not publish.");
  }
  const context = {
    repo: { owner: "owner", repo: "example" },
    ref: "refs/heads/main",
    sha: git("rev-parse", "HEAD"),
    payload: { repository: { id: 737391131 } }
  };
  const env = {
    RUNNER_TEMP: root,
    GITHUB_SHA: context.sha,
    BENCHMARK_COMMIT: context.sha,
    BENCHMARK_RESULT_FILE: file,
    BENCHMARK_RUN_ATTEMPT: "1",
    STAGED_RESULTS_ID: "1287",
    GITHUB_RUN_ID: "123",
    GITHUB_RUN_ATTEMPT: "2",
    GITHUB_SERVER_URL: "https://github.com",
    COMPARISON_OUTCOME: "success"
  };
  if (previous.length === 1 && previous[0] === file) {
    assembleBenchmarkResults({ root, env });
  }
  const calls = [];
  const open = [];
  const blobs = new Map();
  const record = (key, data) => async (parameters) => {
    calls.push({ key, ...parameters });
    return { data };
  };
  const github = {
    rest: {
      git: {
        async createBlob({ content, encoding }) {
          assert.equal(encoding, "utf-8");
          const sha = String(blobs.size + 1).padStart(40, "0");
          blobs.set(sha, content);
          return { data: { sha } };
        },
        createTree: record("tree", { sha: "b".repeat(40) }),
        createCommit: record("commit", { sha: "c".repeat(40) }),
        createRef: record("branch", {})
      },
      pulls: {
        list() {},
        create: record("pull", { html_url: "https://github.com/owner/example/pull/1" })
      }
    },
    async paginate(endpoint, options) {
      assert.equal(endpoint, github.rest.pulls.list);
      assert.deepEqual(options, { ...context.repo, state: "open", base: "main", per_page: 100 });
      return open;
    }
  };
  return {
    root,
    context,
    env,
    github,
    calls,
    open,
    blobs,
    baseTree: git("rev-parse", "HEAD^{tree}")
  };
}

test("the assembly step binds complete NUnit evidence to the measured commit on retry", (t) => {
  const { root, env } = publicationFixture(t);
  copyWorkflowTools(root);
  const decision = path.join(root, "perf-refresh-decision.json");
  const previous = path.join(root, "perf-results", file);
  const candidate = path.join(root, "perf-download", file);
  const output = path.join(root, "outputs");
  const before = fs.readFileSync(previous);
  const stamp = 'start-time="2026-12-09 11:00:00Z" end-time="2026-12-09 11:00:01Z"';
  const name =
    "WallstopStudios.UnityHelpers.Tests.Runtime.Performance.RelationalComponentBenchmarkTests.Benchmark";
  const metadata = JSON.stringify({ commit: env.GITHUB_SHA, Commit: env.GITHUB_SHA });
  const report = `<test-run result="Passed" total="1" failed="0" passed="1" ${stamp}>
    <properties><property name="platform" value="PlayMode"/></properties>
    <test-case fullname="${name}" result="Passed" ${stamp}>
      <output><![CDATA[Sort took 12.34 ms
      ${metadata}]]></output>
    </test-case></test-run>`;
  for (const [xml, error] of [
    [report.replace("</test-run>", ""), /no element found/],
    [report.replaceAll(env.GITHUB_SHA, "b".repeat(40)), /commit/],
    [report.replace(env.GITHUB_SHA, "b".repeat(40)), /commit/],
    [report.replace(metadata, ""), /commit/],
    [report.replace('failed="0"', 'failed="1"'), /NUnit reported a failed run/],
    [report, null]
  ]) {
    fs.rmSync(decision, { force: true });
    fs.writeFileSync(candidate, xml);
    const result = spawnSync("bash", ["-c", step("Assemble perf-results").run], {
      cwd: root,
      env: {
        ...process.env,
        ...env,
        GITHUB_OUTPUT: output,
        EXPECTED_RESULT_FILES: JSON.stringify([file]),
        EXPECTED_RESULT_COUNT: "1",
        ALLOW_BASELINE_REFRESH: "true",
        BENCHMARKS_RESULT: "success"
      },
      encoding: "utf8"
    });
    assert.equal(result.status, error ? 1 : 0, result.stderr);
    if (error) {
      assert.match(result.stderr, error);
      assert.deepEqual(fs.readFileSync(previous), before);
      assert.equal(fs.existsSync(output), false);
    } else {
      assert.equal(fs.readFileSync(previous, "utf8"), xml + "\n");
      assert.equal(fs.readFileSync(output, "utf8"), "complete-matrix=true\n");
    }
  }
});

test("a new App branch proposes only the reviewed files and starts normal checks", async (t) => {
  const input = publicationFixture(t);
  input.open.push({ head: { repo: { id: 111 }, ref: "benchmark-results/999-1" } });
  assert.equal(await openBenchmarkResultsPr(input), "https://github.com/owner/example/pull/1");
  const { calls, context } = input;
  assert.deepEqual(
    calls.map((call) => call.key),
    ["tree", "commit", "branch", "pull"]
  );
  const [tree, commit, branch, pull] = calls;
  assert.equal(tree.base_tree, input.baseTree);
  const allowed = [...evidence, ...deltas].sort();
  assert.deepEqual(tree.tree.map((entry) => entry.path).sort(), allowed);
  for (const entry of tree.tree) {
    assert.equal(entry.content, undefined);
    assert.equal(input.blobs.get(entry.sha), entry.path === evidence[1] ? "old\n" : "fresh\n");
  }
  assert.deepEqual(commit.parents, [context.sha]);
  assert.doesNotMatch(commit.message, /skip ci/i);
  assert.equal(commit.tree, "b".repeat(40));
  assert.equal(branch.ref, "refs/heads/benchmark-results/123-2");
  assert.equal(branch.sha, "c".repeat(40));
  assert.equal(pull.head, "benchmark-results/123-2");
  assert.equal(pull.base, "main");
  assert.equal(pull.draft, false);
  assert.ok(pull.body.startsWith("DISCLOSURE: LLM-GENERATED TEXT\n\n"));
  assert.ok(pull.body.includes("\n**Why**\n\n"));
  assert.ok(pull.body.includes("\n**What**\n\n"));
  assert.ok(pull.body.includes("/commit/" + context.sha));
  assert.ok(pull.body.includes("/actions/runs/123/attempts/1"));
  assert.ok(pull.body.includes("/actions/runs/123/artifacts/1287"));
  assert.ok(!pull.body.includes("/attempts/2"));
});

for (const tracked of [true, false]) {
  test(`failed comparison retains fresh measurements and removes only tracked deltas (tracked=${tracked})`, async (t) => {
    const input = publicationFixture(t, tracked);
    input.env.COMPARISON_OUTCOME = "failure";
    await openBenchmarkResultsPr(input);
    const tree = input.calls[0].tree;
    assert.deepEqual(
      tree.filter((entry) => input.blobs.has(entry.sha)).map((entry) => entry.path),
      evidence
    );
    assert.deepEqual(
      tree.filter((entry) => entry.sha === null).map((entry) => entry.path),
      tracked ? deltas : []
    );
    assert.match(input.calls.at(-1).body, /comparison failed/);
  });
}

test("an open result PR blocks duplicates until it closes, then the next attempt can publish", async (t) => {
  const input = publicationFixture(t);
  input.open.push({
    head: { repo: input.context.payload.repository, ref: "benchmark-results/122-1" },
    html_url: "https://github.com/owner/example/pull/44"
  });
  await assert.rejects(openBenchmarkResultsPr(input), /pull\/44.*benchmark-publication-123-2/);
  assert.deepEqual(input.calls, []);
  assert.equal(input.blobs.size, 0);
  input.open.length = 0;
  input.env.GITHUB_RUN_ATTEMPT = "3";
  await openBenchmarkResultsPr(input);
  assert.equal(input.calls.at(-1).head, "benchmark-results/123-3");
});

test("branch collisions and PR failures keep recovery instructions and never update a ref", async (t) => {
  const input = publicationFixture(t);
  const { git, pulls } = input.github.rest;
  const reject = async () => {
    throw Object.assign(new Error("denied"), { status: 422 });
  };
  const create = git.createRef;
  git.createRef = reject;
  await assert.rejects(
    openBenchmarkResultsPr(input),
    /existing branch.*benchmark-publication-123-2/
  );
  assert.deepEqual(
    input.calls.map((call) => call.key),
    ["tree", "commit"]
  );
  git.createRef = create;
  pulls.create = reject;
  await assert.rejects(
    openBenchmarkResultsPr(input),
    /compare\/main\.\.\.benchmark-results\/123-2.*benchmark-publication-123-2/
  );
  assert.equal(input.calls.at(-1).key, "branch");
});

test("missing files, skipped comparisons, ref or revision mismatches cannot create a branch", async (t) => {
  const input = publicationFixture(t);
  for (const context of [{ ref: "refs/heads/other" }, { sha: "f".repeat(40) }]) {
    await assert.rejects(
      openBenchmarkResultsPr({ ...input, context: { ...input.context, ...context } }),
      /measured main/
    );
  }
  await assert.rejects(
    openBenchmarkResultsPr({ ...input, env: { ...input.env, COMPARISON_OUTCOME: "skipped" } }),
    /comparison outcome/
  );
  fs.rmSync(path.join(input.root, evidence[0]));
  await assert.rejects(openBenchmarkResultsPr(input), /ENOENT/);
  assert.deepEqual(input.calls, []);
  assert.equal(input.blobs.size, 0);
});

test("unchanged XML cannot be relabeled by a newer run or a line ending change", (t) => {
  const input = publicationFixture(t);
  const previous = path.join(input.root, "perf-results", file);
  const before = fs.readFileSync(previous);
  assert.throws(() => assembleBenchmarkResults(input), /unchanged/);
  assert.equal(before.toString("utf8"), "fresh\n");
  const measurement = path.join(input.root, "perf-download", file);
  assert.equal(fs.readFileSync(measurement, "utf8"), "fresh");
  for (const unchanged of ["fresh\r\n", "fresh\n\n", "fresh\r\n \t\r\n"]) {
    fs.writeFileSync(measurement, unchanged);
    assert.throws(() => assembleBenchmarkResults(input), /unchanged/);
  }
  assert.deepEqual(fs.readFileSync(previous), before);
});

test("a Unity upgrade carries forward the XML metadata and drops only the previous result pair", async (t) => {
  const previous = "results-6000.5.2f1-playmode.xml";
  const input = publicationFixture(t, true, [previous]);
  const results = path.join(input.root, "perf-results");
  const baseline = fs.readFileSync(path.join(results, "baseline.json"));
  const metadata = fs.readFileSync(path.join(results, previous + ".meta"));
  assembleBenchmarkResults(input);
  assert.deepEqual(
    fs.readdirSync(results).filter((name) => name.startsWith("results-")),
    [file, file + ".meta"]
  );
  assert.deepEqual(fs.readFileSync(path.join(results, file + ".meta")), metadata);
  assert.deepEqual(fs.readFileSync(path.join(results, "baseline.json")), baseline);
  await openBenchmarkResultsPr(input);
  const tree = input.calls[0].tree;
  assert.deepEqual(
    tree.filter((entry) => entry.sha === null).map((entry) => entry.path),
    ["perf-results/" + previous, "perf-results/" + previous + ".meta"]
  );
  assert.deepEqual(
    tree.filter((entry) => entry.sha !== null).map((entry) => entry.path),
    [...evidence, ...deltas]
  );
});

test("ambiguous and malformed tracked results are rejected before changing files", async (t) => {
  for (const previous of [
    [file, "results-6000.5.2f1-playmode.xml"],
    ["results-unrecognized.xml"]
  ]) {
    const input = publicationFixture(t, true, previous);
    assert.throws(() => assembleBenchmarkResults(input), /one tracked PlayMode result/);
    await assert.rejects(openBenchmarkResultsPr(input), /one tracked PlayMode result/);
    for (const name of previous) {
      assert.equal(fs.readFileSync(path.join(input.root, "perf-results", name), "utf8"), "old\n");
    }
    assert.equal(input.blobs.size, 0);
  }
});

test("artifact, measured source, matrix and attempt mismatches cannot publish on a retry", async (t) => {
  const input = publicationFixture(t);
  for (const override of [
    { STAGED_RESULTS_ID: "" },
    { BENCHMARK_RUN_ATTEMPT: "3" },
    { BENCHMARK_COMMIT: "f".repeat(40) },
    { BENCHMARK_RESULT_FILE: "results-6000.5.2f1-playmode.xml" },
    { BENCHMARK_RESULT_FILE: "baseline.json" }
  ]) {
    const invalid = { ...input, env: { ...input.env, ...override } };
    assert.throws(() => assembleBenchmarkResults(invalid), /measured/);
    await assert.rejects(openBenchmarkResultsPr(invalid), /measured/);
  }
  fs.writeFileSync(path.join(input.root, "perf-download", file), "Different artifact");
  await assert.rejects(openBenchmarkResultsPr(input), /does not match the staged measurement/);
  assert.equal(input.blobs.size, 0);
  assert.deepEqual(input.calls, []);
});
