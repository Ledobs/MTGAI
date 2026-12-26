import { createServer } from "node:http";
import { mkdirSync, readFileSync } from "node:fs";
import { homedir } from "node:os";
import { join, extname } from "node:path";
import { ZodError } from "zod";
import { Store } from "../data/store.js";

const port = Number(process.env.PORT || 4173);
const dir = process.env.DECKLAB_HOME || join(homedir(), ".deck-lab");
mkdirSync(dir, { recursive: true });
const store = new Store(join(dir, "decklab.sqlite"));
const mime: Record<string, string> = {
  ".html": "text/html; charset=utf-8",
  ".js": "text/javascript",
  ".css": "text/css",
  ".svg": "image/svg+xml",
  ".webmanifest": "application/manifest+json",
  ".woff2": "font/woff2",
};
const server = createServer(async (req, res) => {
  const send = (data: unknown, status = 200) => {
    res.writeHead(status, {
      "Content-Type": "application/json; charset=utf-8",
      "Cache-Control": "no-store",
    });
    res.end(JSON.stringify(data));
  };
  const host = req.headers.host;
  if (
    !["localhost:" + port, "127.0.0.1:" + port].includes(host || "") ||
    (req.headers.origin && req.headers.origin !== "http://" + host)
  )
    return send({ error: "Origine refusée." }, 403);
  res.setHeader(
    "Content-Security-Policy",
    "default-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'",
  );
  res.setHeader("X-Content-Type-Options", "nosniff");
  const path = req.url || "/";
  try {
    if (req.method === "GET") {
      if (path === "/api/state") return send(store.state());
      if (/^\/api\/prices\/\d+$/.test(path))
        return send(store.history(Number(path.split("/").at(-1))));
      const file = path === "/" ? "index.html" : path.slice(1);
      if (/^[a-zA-Z0-9_.-]+$/.test(file) && mime[extname(file)]) {
        const data = readFileSync(
          new URL("../public/" + file, import.meta.url),
        );
        res.writeHead(200, { "Content-Type": mime[extname(file)] });
        res.end(data);
        return;
      }
    }
    if (
      req.method === "POST" &&
      path === "/api" &&
      req.headers["content-type"] === "application/json"
    ) {
      const chunks = [];
      let length = 0;
      for await (const chunk of req) {
        length += chunk.length;
        if (length > 12_000_000)
          return send({ error: "Fichier trop volumineux." }, 413);
        chunks.push(chunk);
      }
      const cmd = JSON.parse(Buffer.concat(chunks).toString());
      if (cmd.action === "search") {
        const found = await store.search(cmd.query);
        return send({ ...store.state(), found });
      }
      return send(store.mutate(cmd));
    }
    send({ error: "Introuvable." }, 404);
  } catch (error) {
    if (error instanceof ZodError)
      return send(
        {
          error:
            "Valeur incorrecte ou manquante (" +
            error.issues[0].path.join(".") +
            ").",
        },
        400,
      );
    send(
      {
        error:
          error instanceof Error && !("code" in error)
            ? error.message
            : "Opération impossible. Actualiser et vérifier les données.",
      },
      400,
    );
  }
});
server.listen(port, "127.0.0.1", () =>
  console.log("Deck Lab • http://127.0.0.1:" + port + " • " + dir),
);
