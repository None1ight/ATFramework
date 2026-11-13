import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Workbook, SpreadsheetFile } from '@oai/artifact-tool';

const projectRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const dataRoot = path.resolve(process.argv[2] ?? path.join(projectRoot, 'Content/Battle/Data'));
const schema = await fs.readFile(path.join(projectRoot, 'Content/Battle/Schemas/battle.xml'), 'utf8');
const beans = new Map([...schema.matchAll(/<bean name="([^"]+)"[^>]*>([\s\S]*?)<\/bean>/g)]
  .map(match => [match[1], [...match[2].matchAll(/<var name="([^"]+)" type="([^"]+)"/g)]
    .map(field => [field[1], field[2]])]));
const rows = {
  ActorProfile: [
    ['hero.front', '蕾姆', 'Character', 'Player', 'Player', true, true, false, 'H01', 'hero.front', 'FullCandidates', 2.5, ''],
    ['hero.mage', '优衣', 'Character', 'Player', 'Follow', true, true, false, 'H02', 'hero.mage', 'FullCandidates', 2.5, ''],
    ['enemy.front', '怜', 'Enemy', 'Enemy', 'AI', true, true, false, 'E01', 'enemy.front', 'FullCandidates', 2, ''],
    ['enemy.ranged', '拉姆', 'Enemy', 'Enemy', 'AI', true, true, false, 'E02', 'enemy.ranged', 'StationaryFirst', 2, ''],
    ['npc.villager', '村民', 'Npc', 'Neutral', 'None', true, false, true, 'H01', '', 'FullCandidates', 1.5, 'demo.villager.greeting'],
    ['boss.ruins', '遗迹守卫', 'Boss', 'Enemy', 'AI', true, true, false, 'E01', 'enemy.front', 'StationaryFirst', 1.5, ''],
  ],
  Actor: [
    ['hero.front', 'H01', 160, 0, 30, 0, 8, 6, 100, 5, 1.2, 0.35, 'attack,defend,wait,demo.battlecry,demo.guard,demo.thorns,demo.armorbreak,demo.berserk', 'H01'],
    ['hero.mage', 'H02', 110, 60, 18, 30, 5, 8, 90, 4, 5.5, 0.35, 'attack,defend,wait,fireball,bolt,heal,poison,fury,burn,vigor,remove.fury,remove.empowered,remove.fury.source,demo.regeneration,demo.weakness,demo.slow,demo.cleanse', 'H02'],
    ['enemy.front', 'E01', 100, 0, 22, 0, 6, 5, 110, 4.5, 1.2, 0.35, 'attack,defend,wait', 'E01'],
    ['enemy.ranged', 'E02', 90, 0, 20, 0, 4, 4, 95, 4, 5, 0.35, 'attack,defend,wait', 'E02'],
  ],
  Ability: [
    ['attack', '攻击', 'SingleActor', 4, 0, 0, true, true, true, 100, 0, false, 0, 'PhysicalDamage,0,1,1', 'attack'],
    ['defend', '防御', 'Self', 1, 0, 0, false, false, true, 60, 0, false, 0, 'Defend', 'defend'],
    ['wait', '待机', 'Self', 1, 0, 0, false, false, true, 40, 0, false, 0, '', 'wait'],
    ['fireball', '火球', 'GroundCircle', 4, 6, 2.5, false, true, true, 120, 50, true, 12, 'MagicDamage,10,12,10', 'fireball'],
    ['bolt', '直伤弹', 'SingleActor', 4, 6, 0, false, true, true, 100, 0, false, 0, 'DirectDamage,10', 'bolt'],
    ['heal', '治疗术', 'SingleActor', 3, 6, 0, false, true, true, 80, 0, false, 6, 'Heal,35', 'heal'],
    ['poison', '毒刺', 'SingleActor', 4, 6, 0, false, true, true, 100, 0, false, 8, 'ApplyStatus,sample.poison,1', 'status'],
    ['fury', '振奋', 'Self', 1, 0, 0, false, false, true, 40, 0, false, 0, 'ApplyBuff,sample.fury,1', 'buff'],
    ['burn', '燃烧', 'SingleActor', 4, 6, 0, false, true, true, 100, 0, false, 0, 'ApplyBuff,sample.burn,1', 'buff'],
    ['vigor', '强健', 'Self', 1, 0, 0, false, false, true, 40, 0, false, 0, 'ApplyBuff,sample.vigor,1', 'buff'],
    ['remove.fury', '移除振奋', 'Self', 1, 0, 0, false, false, true, 40, 0, false, 0, 'RemoveBuff,sample.fury,"",""', 'buff'],
    ['remove.empowered', '驱散振奋标签', 'Self', 1, 0, 0, false, false, true, 40, 0, false, 0, 'RemoveBuff,"",empowered,""', 'buff'],
    ['remove.fury.source', '移除指定来源振奋', 'Self', 1, 0, 0, false, false, true, 40, 0, false, 0, 'RemoveBuff,sample.fury,empowered,0:1:24:fury', 'buff'],
    ['demo.battlecry', '战意·叠层增攻', 'Self', 1, 0, 0, false, false, true, 60, 0, false, 0, 'ApplyBuff,demo.battlecry,1', 'heal'],
    ['demo.guard', '铁壁·减伤', 'Self', 1, 0, 0, false, false, true, 60, 0, false, 0, 'ApplyBuff,demo.guard,1', 'heal'],
    ['demo.thorns', '荆棘·受击反伤', 'Self', 1, 0, 0, false, false, true, 60, 0, false, 0, 'ApplyBuff,demo.thorns,1', 'status'],
    ['demo.armorbreak', '破甲·降防', 'SingleActor', 4, 6, 0, false, true, true, 80, 0, false, 0, 'ApplyBuff,demo.armorbreak,1', 'status'],
    ['demo.empowered.strike', '战意重击', 'SingleActor', 4, 0, 0, true, true, true, 120, 0, false, 0, 'PhysicalDamage,0,3,2', 'attack'],
    ['demo.regeneration', '回春·持续治疗', 'SingleActor', 3, 6, 0, false, true, true, 80, 0, false, 4, 'ApplyBuff,demo.regeneration,1', 'heal'],
    ['demo.weakness', '衰弱·降攻', 'SingleActor', 4, 6, 0, false, true, true, 80, 0, false, 4, 'ApplyBuff,demo.weakness,1', 'status'],
    ['demo.slow', '迟缓·降速', 'SingleActor', 4, 6, 0, false, true, true, 80, 0, false, 4, 'ApplyBuff,demo.slow,1', 'status'],
    ['demo.cleanse', '净化·减益Buff', 'SingleActor', 3, 6, 0, false, true, true, 60, 0, false, 3, 'RemoveBuff,"",demo.debuff,""', 'heal'],
    ['demo.berserk', '狂暴·攻守取舍', 'Self', 1, 0, 0, false, false, true, 60, 0, false, 0, 'ApplyBuff,demo.battlecry,1|ApplyBuff,demo.armorbreak,1', 'status'],
  ],
  Status: [['sample.poison', '中毒', 30, 3, 2, 'DirectDamage,6']],
  Spawn: [
    ['demo.h01', 1, 'hero.front', 'Player', -4, -4, 160, 0, -1, 1, 0, 'FullCandidates'],
    ['demo.h02', 2, 'hero.mage', 'Player', -4, -2, 110, 60, -1, 1, 0, 'FullCandidates'],
    ['demo.e01', 3, 'enemy.front', 'Enemy', 4, -4, 100, 0, -1, -1, 0, 'FullCandidates'],
    ['demo.e02', 4, 'enemy.ranged', 'Enemy', 4, 4, 90, 0, -1, -1, 0, 'StationaryFirst'],
  ],
  Encounter: [['demo.2v2', 'demo.rules', 'Normal', 1, 0, 'demo.h01,demo.h02,demo.e01,demo.e02', 20261110, 0]],
  BattleRules: [['demo.rules', 100, 100, 60, 40, 50, 120, 12, 6, 2.5, 10, 10, 12, 10, 2, 'buff-v1', 0, 0, 8]],
  Modifier: [
    ['attack.flat.10', 'Attack', 'Flat', 10, '', 'Integer', 0, '', 0, 0],
    ['attack.flat.15', 'Attack', 'Flat', 15, '', 'Integer', 0, '', 0, 0],
    ['attack.rate.10pct', 'Attack', 'AddRateBp', 1000, '', 'Bp', 0, '', 0, 0],
    ['defense.from.attack', 'Defense', 'Flat', 0, '', 'Derived', 0, 'Attack', 5000, 0],
    ['maxhp.flat.50', 'MaxHp', 'Flat', 50, '', 'Integer', 0, '', 0, 0],
    ['movement.flat.1m', 'MovementBudget', 'Flat', 0, '', 'Metres', 1, '', 0, 0],
    ['demo.attack.rate.30pct', 'Attack', 'AddRateBp', 3000, '', 'Bp', 0, '', 0, 0],
    ['demo.defense.rate.minus50pct', 'Defense', 'AddRateBp', -5000, '', 'Bp', 0, '', 0, 0],
    ['demo.attack.rate.minus30pct', 'Attack', 'AddRateBp', -3000, '', 'Bp', 0, '', 0, 0],
    ['demo.speed.rate.minus30pct', 'Speed', 'AddRateBp', -3000, '', 'Bp', 0, '', 0, 0],
  ],
  Buff: [
    ['sample.fury', 200, 0, 3, 'PerSource', 'SnapshotOnApply', 'attack.flat.10', 'empowered', 'bolt', '', '', '', '', 'FixedAt', 'StackAndRefresh', '', 0, 0, 0, 'immune.fury'],
    ['sample.burn', 60, 20, 2, 'PerSource', 'SnapshotOnApply', '', 'burning,demo.debuff', '', '', 'DirectDamage,6', '', '', 'FixedAt', 'StackAndRefresh', '', 0, 3, 0, 'immune.burn'],
    ['sample.retaliation', 0, 0, 1, 'PerSource', 'SnapshotOnApply', '', 'retaliating', '', '', '', 'sample.heal.on.hit', 'sample.burn.multiplier', 'Infinite', 'Refresh', '', 0, 0, 0, ''],
    ['sample.vigor', 0, 0, 1, 'PerSource', 'SnapshotOnApply', 'maxhp.flat.50', 'vigor', '', '', '', '', '', 'Infinite', 'Refresh', '', 0, 0, 0, ''],
    ['demo.battlecry', 360, 0, 3, 'PerSource', 'SnapshotOnApply', 'demo.attack.rate.30pct', 'demo.buff,battlecry', 'demo.empowered.strike', '', '', '', '', 'FixedAt', 'StackAndRefresh', '', 0, 0, 0, ''],
    ['demo.guard', 240, 0, 1, 'PerSource', 'SnapshotOnApply', '', 'demo.buff,guarded', '', '', '', '', 'demo.guard.incoming', 'FixedAt', 'Refresh', '', 0, 0, 0, ''],
    ['demo.thorns', 240, 0, 1, 'PerSource', 'SnapshotOnApply', '', 'demo.buff,thorns', '', '', '', 'demo.thorns.on.hit', '', 'FixedAt', 'Refresh', '', 0, 0, 0, ''],
    ['demo.regeneration', 200, 40, 1, 'PerSource', 'SnapshotOnApply', '', 'demo.buff,regenerating', '', '', 'Heal,8', '', '', 'FixedAt', 'Refresh', '', 0, 4, 0, ''],
    ['demo.armorbreak', 240, 0, 1, 'PerSource', 'SnapshotOnApply', 'demo.defense.rate.minus50pct', 'demo.debuff,armorbroken', '', '', '', '', '', 'FixedAt', 'Refresh', '', 0, 0, 0, ''],
    ['demo.weakness', 240, 0, 1, 'PerSource', 'SnapshotOnApply', 'demo.attack.rate.minus30pct', 'demo.debuff,weakened', '', '', '', '', '', 'FixedAt', 'Refresh', '', 0, 0, 0, ''],
    ['demo.slow', 240, 0, 1, 'PerSource', 'SnapshotOnApply', 'demo.speed.rate.minus30pct', 'demo.debuff,slowed', '', '', '', '', '', 'FixedAt', 'Refresh', '', 0, 0, 0, ''],
  ],
  ContextRule: [
    ['sample.burn.multiplier', 'HasTag,burning,Target,Before', 0, 15000, 10000, false, ''],
    ['demo.guard.incoming', 'Always', 0, 5000, 10000, true, ''],
  ],
  ReactionRule: [
    ['sample.heal.on.hit', 'DamageTaken', 'ResourceThreshold,Hp,10000,Owner,After', 10000, 3, 10, 'Self', 'Heal,2', false, 0, true, 0],
    ['sample.crit.burn', 'CriticalDamageDealt', 'Always', 2500, -1, 0, 'EventTarget', 'ApplyBuff,sample.burn,1', false, 0, true, 0],
    ['demo.thorns.on.hit', 'DamageTaken', 'Always', 10000, -1, 0, 'EventSource', 'DirectDamage,6', false, 0, true, 0],
  ],
  Relic: [
    ['attack.charm.1', 1, 'attack.flat.10', '', '', '', '', 'attack.charm', 'relic.attack'],
    ['attack.charm.2', 2, 'attack.flat.15', '', '', '', '', 'attack.charm', 'relic.attack'],
    ['ember.charm.1', 1, '', 'sample.burn.multiplier', 'sample.crit.burn', '', '', 'ember.charm', 'relic.ember'],
  ],
};
await fs.mkdir(dataRoot, { recursive: true });
const previewRoot = path.join(projectRoot, 'Tools/BattleContent/.cache/previews');
await fs.mkdir(previewRoot, { recursive: true });
for (const table of schema.matchAll(/<table name="Tb([^"]+)" value="([^"]+)" input="([^"]+)"/g)) {
  const [match, tableName, beanName, fileName] = table;
  if (process.argv.length > 3 && !process.argv.slice(3).includes(tableName)) {
    continue;
  }
  const destination = path.join(dataRoot, fileName);
  if (await fs.access(destination).then(() => true, () => false)) {
    throw new Error(`拒绝覆盖设计师工作簿：${destination}`);
  }
  const fields = beans.get(beanName);
  const tableRows = rows[tableName] ?? [];
  const width = fields.length + 1;
  const matrix = [
    ['##var', ...fields.map(field => field[0])],
    ['##type', ...fields.map(field => field[1])],
    ['##desc', ...fields.map(field => field[0].endsWith('At') ? '逻辑 AT' : field[0].endsWith('Meters') ? '米' : field[0])],
    ...tableRows.map(row => ['', ...row]),
  ];
  if (matrix.some(row => row.length !== width)) {
    throw new Error(`字段数量不匹配：${tableName}`);
  }
  const workbook = Workbook.create();
  const sheet = workbook.worksheets.add(tableName);
  sheet.showGridLines = false;
  const lastColumn = columnName(width);
  const all = sheet.getRange(`A1:${lastColumn}${matrix.length}`);
  all.values = matrix;
  all.format.font.name = 'Arial';
  all.format.font.size = 10;
  all.format.columnWidth = 23;
  all.format.rowHeight = 26;
  sheet.getRange(`A1:${lastColumn}1`).format.fill = '#24384D';
  sheet.getRange(`A1:${lastColumn}1`).format.font.color = '#FFFFFF';
  sheet.getRange(`A1:${lastColumn}1`).format.font.bold = true;
  sheet.getRange(`A2:${lastColumn}3`).format.fill = '#E9EFF4';
  sheet.getRange('A1:A3').format.columnWidth = 12;
  sheet.freezePanes.freezeRows(3);
  sheet.freezePanes.freezeColumns(2);
  workbook.recalculate();
  const inspection = await workbook.inspect({ kind: 'match', searchTerm: '#REF!|#VALUE!|#DIV/0!', options: { useRegex: true, maxResults: 10 }, maxChars: 500 });
  const output = await SpreadsheetFile.exportXlsx(workbook);
  await output.save(destination);
  await fs.rm(`${destination}.inspect.ndjson`, { force: true });
  const preview = await workbook.render({ sheetName: tableName, range: `A1:${columnName(Math.min(width, 8))}${Math.min(matrix.length, 10)}`, scale: 1.5, format: 'png' });
  await fs.writeFile(path.join(previewRoot, `${tableName}.png`), new Uint8Array(await preview.arrayBuffer()));
  console.log(JSON.stringify({ table: tableName, rows: tableRows.length, file: destination, verification: inspection.ndjson }));
}

function columnName(column) {
  let text = '';
  for (let index = column; index > 0; index = Math.floor((index - 1) / 26)) {
    text = String.fromCharCode(65 + (index - 1) % 26) + text;
  }
  return text;
}
