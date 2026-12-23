"use strict";

const { execFileSync } = require("node:child_process");
const fs = require("node:fs");
const path = require("node:path");

const branchPrefix = "benchmark-results/";
const title = "Refresh Unity benchmark measurements";
const evidence = [
  "Tests/PerformanceEvidence/baseline-tests-performance.md",
  "docs/features/relational-components/relational-components.md"
];
const comparison = ["perf-results/perf-deltas.json", "perf-results/perf-deltas.md"].flatMap(
  (file) => [file, file + ".meta"]
);

const versionedResult = /^results-\d+\.\d+\.\d+f\d+-playmode\.xml$/;
const resultAsset = /^results-.*\.xml(?:\.meta)?$/i;
const pair = (file) => [file, file + ".meta"];

function benchmarkInput(root, env, revision) {
  const git = (...args) => execFileSync("git", args, { cwd: root, encoding: "utf8" });
  const [head, baseTree] = git("rev-parse", "HEAD", "HEAD^{tree}").trim().split(/\r?\n/);
  if (
    head !== revision ||
    head !== env.BENCHMARK_COMMIT ||
    ![
      env.GITHUB_RUN_ID,
      env.GITHUB_RUN_ATTEMPT,
      env.BENCHMARK_RUN_ATTEMPT,
      env.STAGED_RESULTS_ID
    ].every((id) => /^[1-9]\d*$/.test(id)) ||
    Number(env.BENCHMARK_RUN_ATTEMPT) > Number(env.GITHUB_RUN_ATTEMPT)
  ) {
    throw new Error("Expected the measured main checkout, staged artifact and run identity.");
  }
  const result = env.BENCHMARK_RESULT_FILE;
  const decision = JSON.parse(
    fs.readFileSync(path.join(env.RUNNER_TEMP, "perf-refresh-decision.json"), "utf8")
  );
  if (
    !versionedResult.test(result) ||
    decision.complete !== true ||
    decision.invalidSuccessfulMatrix !== false ||
    ![decision.expectedFiles, decision.actualFiles].every(
      (files) => Array.isArray(files) && files.length === 1 && files[0] === result
    )
  ) {
    throw new Error("Expected one validated PlayMode result from the measured matrix.");
  }
  const tracked = new Set(
    git("ls-tree", "-z", "--name-only", "HEAD:perf-results").split("\0").filter(Boolean)
  );
  const prior = [...tracked].filter((name) => resultAsset.test(name));
  const previous = prior.find((name) => versionedResult.test(name));
  if (prior.length && (prior.length !== 2 || !previous || !tracked.has(previous + ".meta"))) {
    throw new Error(
      "Expected one tracked PlayMode result and its metadata before replacing the evidence."
    );
  }
  return { head, baseTree, tracked, result, previous };
}

function regularFile(root, file) {
  const source = path.join(root, file);
  const info = fs.lstatSync(source);
  if (!info.isFile() || info.size === 0 || fs.realpathSync(source) !== source) {
    throw new Error(`Expected a nonempty regular file at ${file}.`);
  }
  return source;
}

function normalizedText(source) {
  return fs.readFileSync(source, "utf8").replaceAll("\r\n", "\n");
}

// Unity omits the final newline. Leave the staged artifact intact and apply
// the repository's text convention consistently for comparison and publication.
function resultText(source) {
  const xml = normalizedText(source);
  return xml.endsWith("\n") ? xml : xml + "\n";
}

function assembleBenchmarkResults({ root = process.cwd(), env = process.env } = {}) {
  root = fs.realpathSync(root);
  const { result, previous } = benchmarkInput(root, env, env.GITHUB_SHA);
  const directory = path.join(root, "perf-results");
  const observed = fs.readdirSync(directory).filter((name) => resultAsset.test(name));
  const expected = previous ? pair(previous) : [];
  if (observed.length !== expected.length || observed.some((file) => !expected.includes(file))) {
    throw new Error("Unexpected XML or metadata alongside the tracked PlayMode evidence.");
  }
  for (const asset of expected) {
    regularFile(root, "perf-results/" + asset);
  }
  const source = regularFile(root, "perf-download/" + result);
  const target = path.join(directory, result);
  const xml = resultText(source);
  if (previous) {
    const old = path.join(directory, previous);
    if (xml.trimEnd() === resultText(old).trimEnd()) {
      throw new Error("The staged NUnit report is unchanged from the previous run.");
    }
    if (previous !== result) {
      fs.renameSync(old + ".meta", target + ".meta");
    }
    fs.unlinkSync(old);
  }
  fs.writeFileSync(target, xml, { flag: "wx" });
}

function publicationTree(root, outcome, { tracked, result, previous }) {
  const tree = [];
  const remove =
    previous && previous !== result ? pair(previous).map((name) => "perf-results/" + name) : [];
  for (const file of [...pair("perf-results/" + result), ...evidence, ...comparison, ...remove]) {
    const entry = { path: file, type: "blob", mode: "100644" };
    if (remove.includes(file) || (outcome === "failure" && comparison.includes(file))) {
      if (tracked.has(path.basename(file))) {
        tree.push({ ...entry, sha: null });
      }
      continue;
    }
    const source = regularFile(root, file);
    const content = normalizedText(source);
    if (!content.trim()) {
      throw new Error(`Missing benchmark publication content in ${file}.`);
    }
    tree.push({ ...entry, content });
  }
  return tree;
}

async function openBenchmarkResultsPr({
  github,
  context,
  env = process.env,
  root = process.cwd()
}) {
  const { GITHUB_RUN_ID: run, GITHUB_RUN_ATTEMPT: attempt, COMPARISON_OUTCOME: outcome } = env;
  if (context.ref !== "refs/heads/main" || !["success", "failure"].includes(outcome)) {
    throw new Error("Expected the measured main checkout and comparison outcome.");
  }
  root = fs.realpathSync(root);
  const input = benchmarkInput(root, env, context.sha);
  const { head, baseTree, result } = input;
  const measured = regularFile(root, "perf-download/" + result);
  const current = regularFile(root, "perf-results/" + result);
  if (resultText(measured) !== normalizedText(current)) {
    throw new Error("Assembled XML does not match the staged measurement.");
  }
  const repository = context.repo;
  const branch = `${branchPrefix}${run}-${attempt}`;
  const url = `${env.GITHUB_SERVER_URL}/${repository.owner}/${repository.repo}`;
  const runUrl = `${url}/actions/runs/${run}`;
  const recovery = `Download the benchmark-publication-${run}-${attempt} artifact from ${runUrl}/attempts/${attempt}.`;
  const open = await github.paginate(github.rest.pulls.list, {
    ...repository,
    state: "open",
    base: "main",
    per_page: 100
  });
  const pending = open.find(
    (pull) =>
      pull.head.repo?.id === context.payload.repository.id && pull.head.ref.startsWith(branchPrefix)
  );
  if (pending) {
    throw new Error(
      `Review or close ${pending.html_url} before publishing more results. ${recovery}`
    );
  }

  const git = github.rest.git;
  const entries = publicationTree(root, outcome, input);
  // Send the multi-megabyte XML separately so the tree contains only object IDs.
  for (const entry of entries) {
    if (!entry.content) {
      continue;
    }
    try {
      const { data } = await git.createBlob({
        ...repository,
        content: entry.content,
        encoding: "utf-8"
      });
      entry.sha = data.sha;
      delete entry.content;
    } catch (error) {
      throw new Error(
        `Could not upload ${entry.path} (${error.status ?? "request failed"}). ${recovery}`
      );
    }
  }
  const { data: tree } = await git.createTree({
    ...repository,
    base_tree: baseTree,
    tree: entries
  });
  if (tree.sha === baseTree) {
    throw new Error(`No fresh benchmark changes were generated. ${recovery}`);
  }
  const { data: commit } = await git.createCommit({
    ...repository,
    message: title,
    tree: tree.sha,
    parents: [head]
  });
  // createRef rejects an existing branch, even if the new commit would fast-forward it.
  try {
    await git.createRef({ ...repository, ref: `refs/heads/${branch}`, sha: commit.sha });
  } catch (error) {
    throw new Error(
      `Could not create ${branch} (${error.status ?? "request failed"}). Check for an existing branch and App contents access. ${recovery}`
    );
  }
  const body = [
    "DISCLOSURE: LLM-GENERATED TEXT",
    "",
    "**Why**",
    "",
    `[Unity Benchmarks](${runUrl}/attempts/${env.BENCHMARK_RUN_ATTEMPT}) measured [${head}](${url}/commit/${head}).`,
    "",
    "**What**",
    "",
    `- Update the benchmark tables from the [PlayMode results](${runUrl}/artifacts/${env.STAGED_RESULTS_ID}).`,
    outcome === "success"
      ? "- Refresh the comparison report and keep the acceptance baseline unchanged."
      : "- The baseline comparison failed. Remove any previous comparison and review the run before merging."
  ].join("\n");
  try {
    const { data: pull } = await github.rest.pulls.create({
      ...repository,
      title,
      body,
      base: "main",
      head: branch,
      draft: false
    });
    return pull.html_url;
  } catch (error) {
    throw new Error(
      `Could not open the results PR (${error.status ?? "request failed"}). Check App pull request access and review ${url}/compare/main...${branch}. ${recovery}`
    );
  }
}

if (require.main === module) {
  assembleBenchmarkResults();
}

module.exports = { assembleBenchmarkResults, openBenchmarkResultsPr };
