// Runs worker.js locally on http://127.0.0.1:8787 with a SQLite file standing in for D1,
// so the game and the analysis can be tested without a Cloudflare account.
//   node study/local_server.mjs [db file, default study/local.db]
import http from "node:http";
import { readFileSync } from "node:fs";
import { DatabaseSync } from "node:sqlite";
import worker from "./worker.js";

const file = process.argv[2] || new URL("./local.db", import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, "$1");
const db = new DatabaseSync(file);
db.exec(readFileSync(new URL("./schema.sql", import.meta.url), "utf8"));

// The small part of the D1 API that worker.js uses.
const DB = {
  prepare(sql) {
    const make = (args) => ({
      sql, args,
      bind: (...a) => make(a),
      run: () => db.prepare(sql).run(...args),
      all: async () => ({ results: db.prepare(sql).all(...args) }),
    });
    return make([]);
  },
  async batch(stmts) { db.exec("BEGIN"); try { stmts.forEach((s) => s.run()); db.exec("COMMIT"); } catch (e) { db.exec("ROLLBACK"); throw e; } },
};

http.createServer(async (req, res) => {
  const chunks = [];
  for await (const c of req) chunks.push(c);
  const body = chunks.length ? Buffer.concat(chunks) : undefined;
  const request = new Request("http://127.0.0.1:8787" + req.url, { method: req.method, headers: req.headers, body: req.method === "GET" || req.method === "HEAD" ? undefined : body });
  const r = await worker.fetch(request, { DB });
  res.writeHead(r.status, Object.fromEntries(r.headers));
  res.end(await r.text());
  console.log(new Date().toISOString(), req.method, req.url, r.status);
}).listen(8787, "127.0.0.1", () => console.log("study endpoint on http://127.0.0.1:8787, db " + file));
