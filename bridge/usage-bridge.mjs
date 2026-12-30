import { execFile, execFileSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { promisify } from 'node:util';

const execFileAsync = promisify(execFile);
const VALID_PERIODS = new Set(['today', 'yesterday', '7d', 'cycle', '30d']);

/**
 * 解析命令行参数。
 */
function parseArgs(argv) {
  const command = String(argv[0] || 'fetch').trim().toLowerCase();
  let period = 'today';
  let group = '';
  for (let i = 1; i < argv.length; i += 1) {
    const arg = argv[i];
    if (arg === '--period' && argv[i + 1]) {
      period = String(argv[i + 1]).trim();
      i += 1;
    } else if (arg.startsWith('--period=')) {
      period = arg.slice('--period='.length).trim();
    } else if (arg === '--group' && argv[i + 1]) {
      group = String(argv[i + 1]).trim();
      i += 1;
    } else if (arg.startsWith('--group=')) {
      group = arg.slice('--group='.length).trim();
    }
  }
  return {
    command,
    period: VALID_PERIODS.has(period) ? period : 'today',
    group,
  };
}

/**
 * 查找全局安装的 agy-family 包目录。
 */
function resolveAgyFamilyRoot() {
  const candidates = [];
  if (process.env.APPDATA) {
    candidates.push(join(process.env.APPDATA, 'npm', 'node_modules', 'agy-family'));
  }
  candidates.push(join(homedir(), 'AppData', 'Roaming', 'npm', 'node_modules', 'agy-family'));

  for (const dir of candidates) {
    if (existsSync(join(dir, 'packages', 'core', 'src', 'index.mjs'))) {
      return dir;
    }
  }

  try {
    const npmCmd = process.platform === 'win32' ? 'npm.cmd' : 'npm';
    const globalRoot = execFileSync(npmCmd, ['root', '-g'], {
      encoding: 'utf8',
      timeout: 5000,
      windowsHide: true,
    }).trim();
    const fallback = join(globalRoot, 'agy-family');
    if (existsSync(join(fallback, 'packages', 'core', 'src', 'index.mjs'))) {
      return fallback;
    }
  } catch {
    // 忽略探测异常，由后续抛出中文提示。
  }

  throw new Error('未找到全局安装的 agy-family，请先执行 npm install -g agy-family');
}

function round1(val) {
  return Math.round((Number(val) || 0) * 10) / 10;
}

function toFiniteNumber(val) {
  if (val === null || val === undefined || val === '') return null;
  const num = Number(val);
  return Number.isFinite(num) ? num : null;
}

function formatRelativeSeen(ms) {
  if (!ms) return '';
  const diffMin = Math.max(0, Math.floor((Date.now() - Number(ms)) / 60000));
  if (diffMin < 1) return '刚刚';
  if (diffMin < 60) return `${diffMin}分钟前`;
  const diffHr = Math.floor(diffMin / 60);
  if (diffHr < 24) return `${diffHr}小时前`;
  return `${Math.floor(diffHr / 24)}天前`;
}

function formatShortTime(isoOrMs) {
  if (!isoOrMs) return '';
  try {
    const d = new Date(isoOrMs);
    if (Number.isNaN(d.getTime())) return '';
    const mm = String(d.getMonth() + 1).padStart(2, '0');
    const dd = String(d.getDate()).padStart(2, '0');
    const hh = String(d.getHours()).padStart(2, '0');
    const mi = String(d.getMinutes()).padStart(2, '0');
    return `${mm}-${dd} ${hh}:${mi}`;
  } catch {
    return '';
  }
}

/**
 * 邮箱脱敏，避免输出完整邮箱地址。
 */
function sanitizeEmailHint(rawEmail, maskEmailHint) {
  const s = String(rawEmail || '').trim();
  if (!s) return '';
  if (s.includes('***')) return s;
  if (typeof maskEmailHint === 'function') {
    return String(maskEmailHint(s) || '');
  }
  const at = s.indexOf('@');
  if (at <= 0) return '';
  const local = s.slice(0, at);
  const domain = s.slice(at);
  const keep = Math.min(2, local.length);
  return `${local.slice(0, keep)}***${domain}`;
}

function buildQuotaSlot(slot, formatResetCountdown) {
  if (!slot || typeof slot !== 'object') {
    return {
      fiveHourPct: null,
      fiveHourCountdown: '',
      weeklyPct: null,
      weeklyCountdown: '',
    };
  }
  const fiveHourPct = slot.fiveHourPct !== null && slot.fiveHourPct !== undefined
    ? round1(slot.fiveHourPct)
    : null;
  const weeklyPct = slot.weeklyPct !== null && slot.weeklyPct !== undefined
    ? round1(slot.weeklyPct)
    : null;
  return {
    fiveHourPct,
    fiveHourCountdown: slot.fiveHourResetAt ? String(formatResetCountdown(slot.fiveHourResetAt) || '') : '',
    weeklyPct,
    weeklyCountdown: slot.weeklyResetAt ? String(formatResetCountdown(slot.weeklyResetAt) || '') : '',
  };
}

function buildPoolUsage(pool, fallbackQuotaPct, isGroup = false, rawChildPools = []) {
  const defaultQuota = toFiniteNumber(fallbackQuotaPct) ?? 25;
  const hasPoolObj = Boolean(pool && typeof pool === 'object');
  const quotaPct = (hasPoolObj ? toFiniteNumber(pool.quotaPct) : null) ?? defaultQuota;
  const directUsed = hasPoolObj
    ? (isGroup
      ? (toFiniteNumber(pool.groupPoolPct) ?? toFiniteNumber(pool.memberPoolPct))
      : (toFiniteNumber(pool.memberPoolPct) ?? toFiniteNumber(pool.groupPoolPct)))
    : null;

  const validChildPools = isGroup && Array.isArray(rawChildPools)
    ? rawChildPools.filter((cp) => cp && typeof cp === 'object')
    : [];
  const childValues = validChildPools
    .map((cp) => toFiniteNumber(cp.memberPoolPct))
    .filter((v) => v !== null);
  const childSum = childValues.length > 0
    ? round1(childValues.reduce((sum, v) => sum + Math.max(0, v), 0))
    : null;
  const anyChildAvailable = validChildPools.some((cp) => Boolean(cp.available));

  let usedPct = directUsed ?? 0;
  let usedChildFallback = false;
  if (isGroup && childSum !== null && (directUsed === null || (directUsed <= 0 && childSum > 0))) {
    usedPct = childSum;
    usedChildFallback = true;
  }

  if (!hasPoolObj && !usedChildFallback) {
    return {
      available: false,
      usedPct: 0,
      quotaPct: round1(defaultQuota),
      quotaUsedPct: 0,
      status: 'ok',
      unlimited: false,
    };
  }

  const finalUsedPct = Math.max(0, usedPct);
  const unlimited = hasPoolObj ? Boolean(pool.unlimited) : false;
  const serverRatio = hasPoolObj && !usedChildFallback ? toFiniteNumber(pool.quotaUsedPct) : null;
  const rawRatio = serverRatio !== null
    ? serverRatio
    : (quotaPct > 0 ? (finalUsedPct / quotaPct) * 100 : 0);
  const quotaUsedPct = unlimited ? 0 : round1(Math.max(0, rawRatio));
  let status = hasPoolObj ? String(pool.status || 'ok') : 'ok';
  if (!unlimited) {
    if (quotaUsedPct > 100 + 1e-6) status = 'over';
    else if (quotaUsedPct >= 80) status = 'warn';
    else status = 'ok';
  }
  const available = hasPoolObj
    ? (Boolean(pool.available) || (usedChildFallback && anyChildAvailable))
    : anyChildAvailable;

  return {
    available,
    usedPct: round1(finalUsedPct),
    quotaPct: round1(quotaPct),
    quotaUsedPct,
    status,
    unlimited,
  };
}

/**
 * 选取决定该单元上限风险的主要池（Gemini 或 Claude）。
 */
function pickLimitingPool(gemini, claude, fallbackPoolName = '') {
  const candidates = [];
  if (gemini.available) candidates.push({ key: 'gemini', pool: gemini });
  if (claude.available) candidates.push({ key: 'claude', pool: claude });

  if (!candidates.length) {
    const key = fallbackPoolName === 'thirdParty' ? 'claude' : 'gemini';
    const pool = key === 'claude' ? claude : gemini;
    return { limitingPool: key, limitingUsedPct: pool.usedPct, limitingQuotaUsedPct: pool.quotaUsedPct, status: pool.status, overPct: 0 };
  }

  candidates.sort((a, b) => {
    const ratioDiff = b.pool.quotaUsedPct - a.pool.quotaUsedPct;
    if (Math.abs(ratioDiff) > 1e-6) return ratioDiff;
    return b.pool.usedPct - a.pool.usedPct;
  });

  const best = candidates[0];
  const overPct = !best.pool.unlimited && best.pool.quotaPct > 0 && best.pool.usedPct > best.pool.quotaPct
    ? round1(best.pool.usedPct - best.pool.quotaPct)
    : 0;

  return {
    limitingPool: best.key,
    limitingUsedPct: best.pool.usedPct,
    limitingQuotaUsedPct: best.pool.quotaUsedPct,
    status: best.pool.status,
    overPct,
  };
}

/**
 * 读取服务端返回的 quotaGroups；未配置绑定组时返回空数组。
 */
function resolveEffectiveQuotaGroups(board) {
  return Array.isArray(board?.quotaGroups) ? board.quotaGroups : [];
}

async function loadContext(groupSelector) {
  const root = resolveAgyFamilyRoot();
  const bin = join(root, 'packages', 'cli', 'bin', 'agy-family.mjs');
  const coreMod = await import(pathToFileURL(join(root, 'packages', 'core', 'src', 'index.mjs')).href);
  const clientStateMod = await import(pathToFileURL(join(root, 'packages', 'cli', 'src', 'client-state.mjs')).href);
  const hostMod = await import(pathToFileURL(join(root, 'packages', 'cli', 'src', 'host.mjs')).href);

  const home = homedir();
  const clientState = clientStateMod.readClientMemberships(home);
  const allJoined = Array.isArray(clientState?.memberships) ? clientState.memberships : [];
  const host = groupSelector ? hostMod.resolveHostEntry(groupSelector) : hostMod.resolveHostEntry('');
  const selectedJoined = groupSelector
    ? clientStateMod.findMembershipBySelector(allJoined, groupSelector)
    : (allJoined[0] || null);

  if (groupSelector && !host && !selectedJoined) {
    throw new Error(`未找到家庭组 "${groupSelector}"`);
  }

  const targetUrl = (groupSelector ? (host?.url || selectedJoined?.url) : (selectedJoined?.url || host?.url)) || '';
  if (!targetUrl) {
    throw new Error('尚未加入或绑定家庭组，请先执行 agy-family join');
  }

  const saved = hostMod.savedBoardCredentials(targetUrl, {
    host,
    clients: allJoined,
    client: selectedJoined,
  });

  if (!saved.viewKey && !saved.token && !saved.adminKey) {
    throw new Error('缺少看板访问凭证，请重新运行 agy-family join');
  }

  const matchedJoined = selectedJoined && coreMod.sameBoardUrl(selectedJoined.url, targetUrl)
    ? selectedJoined
    : allJoined.find((m) => coreMod.sameBoardUrl(m.url, targetUrl)) || null;

  return {
    bin,
    coreMod,
    targetUrl,
    saved,
    matchedJoined,
  };
}

async function doFetch(period, groupSelector) {
  const { coreMod, targetUrl, saved, matchedJoined } = await loadContext(groupSelector);
  const board = await coreMod.fetchBoardSummary({
    url: targetUrl,
    viewKey: saved.viewKey,
    token: saved.token,
    adminKey: saved.adminKey,
    period,
    timeoutMs: 12000,
  });

  const currentMemberId = String(matchedJoined?.memberId || '');
  const currentMemberName = String(matchedJoined?.memberName || '');
  const rawMembers = Array.isArray(board?.members) ? board.members : [];

  const normalizedMembers = rawMembers.map((m) => {
    const id = String(m.id || '');
    const name = String(m.name || '未命名');
    const isSelf = Boolean(
      (currentMemberId && id === currentMemberId)
      || (currentMemberName && name === currentMemberName),
    );
    const gemini = buildPoolUsage(m.subscriptionUsage?.gemini, m.quotaPct, false);
    const claude = buildPoolUsage(m.subscriptionUsage?.thirdParty, m.quotaPct, false);
    const devices = (Array.isArray(m.recentDevices) ? m.recentDevices : [])
      .slice(0, 4)
      .map((d) => ({
        tag: String(d?.tag || ''),
        usageThroughText: formatShortTime(d?.usageThroughAt),
      }))
      .filter((d) => d.tag || d.usageThroughText);

    return {
      id,
      name,
      role: String(m.role || 'member'),
      color: String(m.color || '#38bdf8'),
      isSelf,
      isMaster: m.role === 'manager',
      online: Boolean(m.online),
      quotaPct: round1(m.quotaPct ?? 25),
      gemini,
      claude,
      limitingPoolRaw: String(m.limitingQuotaPool || ''),
      sharePct: round1(m.sharePct || 0),
      usedTokens: Math.round(Number(m.usedTokens || 0)),
      steps: Math.round(Number(m.steps || 0)),
      usedUsd: Math.round(Number(m.usedUsd || 0) * 100) / 100,
      cacheHitPct: round1(m.cacheHitPct || 0),
      desktopPct: round1(m.sources?.desktopPct || 0),
      cliPct: round1(m.sources?.cliPct || 0),
      orcaPct: round1(m.sources?.orcaPct || 0),
      t3codePct: round1(m.sources?.t3codePct || 0),
      acpPct: round1(m.sources?.acpPct || 0),
      topModels: (Array.isArray(m.topModels) ? m.topModels : []).slice(0, 3).map((tm) => ({
        model: String(tm.model || ''),
        sharePct: round1(tm.sharePct || 0),
        usd: Math.round(Number(tm.usd || 0) * 100) / 100,
      })),
      lastSeenAt: Number(m.lastSeenAt || 0) || null,
      lastSeenText: formatRelativeSeen(m.lastSeenAt),
      emailHint: sanitizeEmailHint(m.emailHint, coreMod.maskEmailHint),
      devices,
    };
  });

  const memberById = new Map(normalizedMembers.map((m) => [m.id, m]));
  const rawMemberById = new Map(rawMembers.map((m) => [String(m.id || ''), m]));
  const rawGroups = resolveEffectiveQuotaGroups(board, rawMembers);
  const groupedMemberIds = new Set();
  const units = [];

  for (const g of rawGroups) {
    const memberIds = Array.isArray(g.memberIds) ? g.memberIds.map(String) : [];
    const children = memberIds.map((id) => memberById.get(id)).filter(Boolean);
    const rawChildren = memberIds.map((id) => rawMemberById.get(id)).filter(Boolean);
    if (!children.length) continue;

    memberIds.forEach((id) => groupedMemberIds.add(id));
    const quotaPct = round1(g.quotaPct ?? children[0].quotaPct ?? 25);
    const gemini = buildPoolUsage(
      g.subscriptionUsage?.gemini,
      quotaPct,
      true,
      rawChildren.map((c) => c.subscriptionUsage?.gemini),
    );
    const claude = buildPoolUsage(
      g.subscriptionUsage?.thirdParty,
      quotaPct,
      true,
      rawChildren.map((c) => c.subscriptionUsage?.thirdParty),
    );
    const lim = pickLimitingPool(gemini, claude, g.limitingQuotaPool);

    const devices = [];
    for (const child of children) {
      for (const dev of child.devices) {
        if (devices.length < 4) {
          devices.push({
            tag: `${child.name.slice(0, 6)} · ${dev.tag}`,
            usageThroughText: dev.usageThroughText,
          });
        }
      }
    }

    const lastSeenAt = Number(g.lastSeenAt || 0)
      || Math.max(0, ...children.map((c) => Number(c.lastSeenAt || 0)))
      || null;

    units.push({
      id: String(g.id || memberIds.join('_')),
      kind: 'group',
      name: String(g.name || children.map((c) => c.name).join(' + ')),
      color: String(g.color || children[0].color || '#0891b2'),
      isSelf: children.some((c) => c.isSelf),
      isMaster: children.some((c) => c.isMaster),
      online: children.some((c) => c.online),
      onlineCount: children.filter((c) => c.online).length,
      memberCount: children.length,
      quotaPct,
      limitingPool: lim.limitingPool,
      limitingUsedPct: lim.limitingUsedPct,
      limitingQuotaUsedPct: lim.limitingQuotaUsedPct,
      quotaStatus: lim.status,
      overPct: lim.overPct,
      gemini,
      claude,
      sharePct: round1(g.sharePct || 0),
      usedTokens: Math.round(Number(g.usedTokens || 0)),
      steps: Math.round(Number(g.steps || 0)),
      usedUsd: Math.round(Number(g.usedUsd || 0) * 100) / 100,
      cacheHitPct: round1(g.cacheHitPct || 0),
      desktopPct: round1(g.sources?.desktopPct || 0),
      cliPct: round1(g.sources?.cliPct || 0),
      orcaPct: round1(g.sources?.orcaPct || 0),
      t3codePct: round1(g.sources?.t3codePct || 0),
      acpPct: round1(g.sources?.acpPct || 0),
      topModels: (Array.isArray(g.topModels) ? g.topModels : []).slice(0, 3).map((tm) => ({
        model: String(tm.model || ''),
        sharePct: round1(tm.sharePct || 0),
        usd: Math.round(Number(tm.usd || 0) * 100) / 100,
      })),
      lastSeenText: formatRelativeSeen(lastSeenAt),
      emailHint: children.find((c) => c.isSelf)?.emailHint || children[0].emailHint || '',
      devices,
      children: children.map((c) => ({
        id: c.id,
        name: c.name,
        role: c.role,
        isSelf: c.isSelf,
        online: c.online,
        color: c.color,
        // 严格读取单号自身贡献 memberPoolPct，绝不误取组总值。
        geminiPct: c.gemini.usedPct,
        claudePct: c.claude.usedPct,
        sharePct: c.sharePct,
        usedTokens: c.usedTokens,
        steps: c.steps,
        usedUsd: c.usedUsd,
        cacheHitPct: c.cacheHitPct,
        topModel: c.topModels[0]?.model || '',
        lastSeenText: c.lastSeenText,
        emailHint: c.emailHint,
      })),
    });
  }

  for (const m of normalizedMembers) {
    if (groupedMemberIds.has(m.id)) continue;
    const lim = pickLimitingPool(m.gemini, m.claude, m.limitingPoolRaw);
    units.push({
      id: m.id,
      kind: 'member',
      name: m.name,
      color: m.color,
      isSelf: m.isSelf,
      isMaster: m.isMaster,
      online: m.online,
      onlineCount: m.online ? 1 : 0,
      memberCount: 1,
      quotaPct: m.quotaPct,
      limitingPool: lim.limitingPool,
      limitingUsedPct: lim.limitingUsedPct,
      limitingQuotaUsedPct: lim.limitingQuotaUsedPct,
      quotaStatus: lim.status,
      overPct: lim.overPct,
      gemini: m.gemini,
      claude: m.claude,
      sharePct: m.sharePct,
      usedTokens: m.usedTokens,
      steps: m.steps,
      usedUsd: m.usedUsd,
      cacheHitPct: m.cacheHitPct,
      desktopPct: m.desktopPct,
      cliPct: m.cliPct,
      orcaPct: m.orcaPct,
      t3codePct: m.t3codePct,
      acpPct: m.acpPct,
      topModels: m.topModels,
      lastSeenText: m.lastSeenText,
      emailHint: m.emailHint,
      devices: m.devices,
      children: [],
    });
  }

  // “我”始终置顶，其余按周限额占比降序、金额降序、Tokens 降序。
  units.sort((a, b) => {
    if (a.isSelf !== b.isSelf) return a.isSelf ? -1 : 1;
    const ratioDiff = b.limitingQuotaUsedPct - a.limitingQuotaUsedPct;
    if (Math.abs(ratioDiff) > 1e-6) return ratioDiff;
    const usdDiff = b.usedUsd - a.usedUsd;
    if (Math.abs(usdDiff) > 1e-6) return usdDiff;
    return b.usedTokens - a.usedTokens;
  });

  const s = board?.summary || {};
  const mq = board?.masterSubscriptionQuota || null;

  return {
    ok: true,
    error: '',
    fetchedAt: new Date().toISOString(),
    period: String(board?.period || period),
    boardTitle: String(board?.boardTitle || matchedJoined?.boardTitle || '家庭组用量'),
    onlineCount: Number(s.onlineCount || 0),
    memberCount: Number(s.memberCount || normalizedMembers.length),
    maxMembers: Number(s.maxMembers || 6),
    quotaResetCountdown: s.quotaResetAt ? String(coreMod.formatResetCountdown(s.quotaResetAt) || '') : '',
    poolUsedPct: s.poolUsedPct !== null && s.poolUsedPct !== undefined ? round1(s.poolUsedPct) : null,
    overQuotaCount: units.filter((u) => u.quotaStatus === 'over').length,
    masterQuota: {
      configured: Boolean(mq?.configured),
      planTier: String(mq?.planTier || ''),
      gemini: buildQuotaSlot(mq?.gemini, coreMod.formatResetCountdown),
      thirdParty: buildQuotaSlot(mq?.thirdParty, coreMod.formatResetCountdown),
    },
    units,
  };
}

async function doSync(period, groupSelector) {
  const { bin } = await loadContext(groupSelector);
  const cliArgs = [bin, 'sync'];
  if (groupSelector) {
    cliArgs.push('--group', groupSelector);
  }

  let syncMessage = '已完成同步';
  try {
    const { stdout, stderr } = await execFileAsync(process.execPath, cliArgs, {
      timeout: 25000,
      windowsHide: true,
      encoding: 'utf8',
    });
    const lines = `${stdout || ''}\n${stderr || ''}`
      .split(/\r?\n/)
      .map((l) => l.trim())
      .filter(Boolean);
    syncMessage = lines.find((l) => l.startsWith('✓') || /synced|同步/i.test(l)) || lines[0] || '已完成同步';
  } catch (err) {
    const detail = err?.stderr || err?.stdout || err?.message || '同步失败';
    syncMessage = `同步失败: ${String(detail).trim().split(/\r?\n/)[0]}`;
  }

  const data = await doFetch(period, groupSelector);
  return {
    ...data,
    syncMessage,
  };
}

async function doOpenUrl(groupSelector) {
  const { bin } = await loadContext(groupSelector);
  const cliArgs = [bin, 'open', '--link'];
  if (groupSelector) {
    cliArgs.push('--group', groupSelector);
  }
  const { stdout } = await execFileAsync(process.execPath, cliArgs, {
    timeout: 15000,
    windowsHide: true,
    encoding: 'utf8',
  });
  const match = String(stdout || '').match(/https:\/\/[^\s]+/);
  if (!match) {
    throw new Error('未获取到有效网页看板链接');
  }
  return {
    ok: true,
    url: match[0],
  };
}

async function main() {
  const { command, period, group } = parseArgs(process.argv.slice(2));
  let result;
  if (command === 'fetch') {
    result = await doFetch(period, group);
  } else if (command === 'sync') {
    result = await doSync(period, group);
  } else if (command === 'open-url') {
    result = await doOpenUrl(group);
  } else {
    throw new Error(`不支持的命令: ${command}`);
  }
  process.stdout.write(`${JSON.stringify(result)}\n`);
}

main().catch((err) => {
  const message = err?.message || String(err);
  process.stdout.write(`${JSON.stringify({ ok: false, error: message })}\n`);
  process.exitCode = 1;
});
