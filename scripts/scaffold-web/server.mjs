#!/usr/bin/env node
/**
 * Loopback-only web UI for the developer module scaffold CLI.
 * Every preview, validation and write is delegated to the existing CLI so its
 * path, symlink, collision and no-overwrite checks remain the single source of truth.
 */

import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { FIELD_TYPES, SUPPORTED_EDITIONS, SUPPORTED_TEMPLATE_VERSIONS, ALLOWED_MENU_ICONS, BUILTIN_PARENT_MENU_CODES } from '../scaffold/constants.mjs';

const currentDirectory = path.dirname(fileURLToPath(import.meta.url));
export const repositoryRoot = path.resolve(currentDirectory, '../..');
const publicDirectory = path.join(currentDirectory, 'public');
const cliPath = path.join(repositoryRoot, 'scripts', 'scaffold-module.mjs');
const MAX_BODY_BYTES = 256 * 1024;
const MAX_OUTPUT_BYTES = 2 * 1024 * 1024;
const CLI_TIMEOUT_MS = 60_000;
const LOOPBACK_HOSTS = new Set(['localhost', '127.0.0.1', '[::1]']);

const staticFiles = new Map([
  ['/', ['index.html', 'text/html; charset=utf-8']],
  ['/app.js', ['app.js', 'text/javascript; charset=utf-8']],
  ['/style.css', ['style.css', 'text/css; charset=utf-8']],
]);

function sendJson(response, statusCode, payload) {
  const body = JSON.stringify(payload);
  response.writeHead(statusCode, {
    'Content-Type': 'application/json; charset=utf-8',
    'Content-Length': Buffer.byteLength(body),
    'Cache-Control': 'no-store',
  });
  response.end(body);
}

function setSecurityHeaders(response) {
  response.setHeader('X-Content-Type-Options', 'nosniff');
  response.setHeader('X-Frame-Options', 'DENY');
  response.setHeader('Referrer-Policy', 'no-referrer');
  response.setHeader('Content-Security-Policy', "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'");
  response.setHeader('Cache-Control', 'no-store');
}

function isLoopbackUrl(value, expectedPort) {
  try {
    const url = new URL(value);
    const port = url.port || (url.protocol === 'https:' ? '443' : '80');
    return url.protocol === 'http:'
      && LOOPBACK_HOSTS.has(url.hostname.toLowerCase())
      && Number(port) === Number(expectedPort);
  } catch {
    return false;
  }
}

function requestIsLocal(request, port) {
  const hostHeader = request.headers.host;
  if (!hostHeader || !isLoopbackUrl(`http://${hostHeader}`, port)) return false;

  const origin = request.headers.origin;
  if (origin && !isLoopbackUrl(origin, port)) return false;
  if (request.headers['sec-fetch-site'] === 'cross-site') return false;
  return true;
}

async function readJsonBody(request) {
  const contentType = String(request.headers['content-type'] ?? '').split(';', 1)[0].trim().toLowerCase();
  if (contentType !== 'application/json') {
    throw Object.assign(new Error('Content-Type must be application/json.'), { statusCode: 415 });
  }

  const declaredLength = Number(request.headers['content-length'] ?? 0);
  if (declaredLength > MAX_BODY_BYTES) {
    throw Object.assign(new Error('Request body is too large.'), { statusCode: 413 });
  }

  const chunks = [];
  let size = 0;
  for await (const chunk of request) {
    size += chunk.length;
    if (size > MAX_BODY_BYTES) {
      throw Object.assign(new Error('Request body is too large.'), { statusCode: 413 });
    }
    chunks.push(chunk);
  }

  try {
    return JSON.parse(Buffer.concat(chunks).toString('utf8'));
  } catch {
    throw Object.assign(new Error('Request body must contain valid JSON.'), { statusCode: 400 });
  }
}

function runCli(command, spec, target) {
  const temporaryDirectory = fs.mkdtempSync(path.join(os.tmpdir(), 'enterprise-admin-scaffold-web-'));
  const specPath = path.join(temporaryDirectory, 'module.spec.json');
  fs.writeFileSync(specPath, JSON.stringify(spec), { encoding: 'utf8', flag: 'wx' });

  return new Promise((resolve, reject) => {
    const args = [cliPath, command, '--spec', specPath, '--target', target, '--json'];
    if (command === 'generate') args.push('--apply');
    const child = spawn(process.execPath, args, {
      cwd: repositoryRoot,
      windowsHide: true,
      stdio: ['ignore', 'pipe', 'pipe'],
    });
    let stdout = '';
    let stderr = '';
    let outputSize = 0;
    let settled = false;

    const finish = (error, value) => {
      if (settled) return;
      settled = true;
      clearTimeout(timeout);
      fs.rmSync(temporaryDirectory, { recursive: true, force: true });
      if (error) reject(error);
      else resolve(value);
    };

    const collect = (stream, kind) => {
      stream.on('data', (chunk) => {
        outputSize += chunk.length;
        if (outputSize > MAX_OUTPUT_BYTES) {
          child.kill();
          finish(Object.assign(new Error('Scaffold CLI output exceeded the safety limit.'), { statusCode: 502 }));
          return;
        }
        if (kind === 'stdout') stdout += chunk.toString('utf8');
        else stderr += chunk.toString('utf8');
      });
    };
    collect(child.stdout, 'stdout');
    collect(child.stderr, 'stderr');

    const timeout = setTimeout(() => {
      child.kill();
      finish(Object.assign(new Error('Scaffold CLI timed out.'), { statusCode: 504 }));
    }, CLI_TIMEOUT_MS);

    child.on('error', (error) => finish(Object.assign(new Error(`Unable to start scaffold CLI: ${error.message}`), { statusCode: 502 })));
    child.on('close', (code) => {
      const output = code === 0 ? stdout.trim() : (stderr.trim() || stdout.trim());
      try {
        finish(null, { report: JSON.parse(output), exitCode: code ?? 1 });
      } catch {
        finish(Object.assign(new Error('Scaffold CLI returned an unreadable report.'), { statusCode: 502 }));
      }
    });
  });
}

export function createScaffoldServer({ root = repositoryRoot } = {}) {
  const workspaceRoot = path.resolve(root);
  return http.createServer(async (request, response) => {
    setSecurityHeaders(response);
    const port = request.socket.localPort;

    if (!requestIsLocal(request, port)) {
      sendJson(response, 403, { error: 'This developer tool only accepts requests from its local browser origin.' });
      return;
    }

    const requestUrl = new URL(request.url ?? '/', `http://${request.headers.host}`);
    if (request.method === 'GET' && requestUrl.pathname === '/api/metadata') {
      sendJson(response, 200, {
        workspaceRoot,
        templateVersions: SUPPORTED_TEMPLATE_VERSIONS,
        editions: SUPPORTED_EDITIONS,
        fieldTypes: FIELD_TYPES,
        menuIcons: ALLOWED_MENU_ICONS,
        parentMenuCodes: BUILTIN_PARENT_MENU_CODES,
      });
      return;
    }

    if (request.method === 'POST' && requestUrl.pathname === '/api/scaffold') {
      try {
        const body = await readJsonBody(request);
        const action = body?.action;
        const target = body?.target;
        if (!['preview', 'validate', 'generate'].includes(action)) {
          sendJson(response, 400, { error: 'action must be preview, validate or generate.' });
          return;
        }
        if (typeof target !== 'string' || !target.trim() || target.length > 2048) {
          sendJson(response, 400, { error: 'target must be a workspace directory path of at most 2048 characters.' });
          return;
        }
        if (!body.spec || typeof body.spec !== 'object' || Array.isArray(body.spec)) {
          sendJson(response, 400, { error: 'spec must be a JSON object.' });
          return;
        }
        if (action === 'generate' && body.confirmed !== true) {
          sendJson(response, 400, { error: 'File generation requires an explicit confirmation.' });
          return;
        }

        const result = await runCli(action, body.spec, target.trim());
        sendJson(response, 200, result);
      } catch (error) {
        sendJson(response, error.statusCode ?? 500, { error: error.message });
      }
      return;
    }

    if (request.method === 'GET' && staticFiles.has(requestUrl.pathname)) {
      const [fileName, contentType] = staticFiles.get(requestUrl.pathname);
      try {
        const content = fs.readFileSync(path.join(publicDirectory, fileName));
        response.writeHead(200, { 'Content-Type': contentType, 'Content-Length': content.length });
        response.end(content);
      } catch {
        sendJson(response, 500, { error: 'Unable to load the scaffold web UI.' });
      }
      return;
    }

    sendJson(response, 404, { error: 'Not found.' });
  });
}

export async function startScaffoldServer({ port = Number(process.env.SCAFFOLD_WEB_PORT ?? 4179), root = repositoryRoot } = {}) {
  if (!Number.isInteger(port) || port < 0 || port > 65535) {
    throw new Error('SCAFFOLD_WEB_PORT must be an integer between 0 and 65535.');
  }
  const server = createScaffoldServer({ root });
  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, '127.0.0.1', resolve);
  });
  const boundPort = server.address().port;
  return { server, url: `http://127.0.0.1:${boundPort}` };
}

const invokedPath = process.argv[1] ? pathToFileURL(path.resolve(process.argv[1])).href : '';
if (invokedPath === import.meta.url) {
  startScaffoldServer().then(({ server, url }) => {
    console.log(`EnterpriseAdmin module scaffold UI: ${url}`);
    console.log('Local developer tool only. Press Ctrl+C to stop.');
    const shutdown = () => server.close(() => process.exit(0));
    process.once('SIGINT', shutdown);
    process.once('SIGTERM', shutdown);
  }).catch((error) => {
    console.error(`Unable to start scaffold web UI: ${error.message}`);
    process.exitCode = 1;
  });
}
