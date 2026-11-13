import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { FileBlob, SpreadsheetFile } from '@oai/artifact-tool';

const projectRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const fixtureRoot = path.join(projectRoot, 'Tools/BattleContent/Fixtures');
const sourceRoot = path.join(projectRoot, 'Content/Battle/Data');
const workbookNames = {
  Ability: 'Ability技能配置表.xlsx',
  Actor: 'Actor角色配置表.xlsx',
  ActorProfile: 'ActorProfile角色档案配置表.xlsx',
  BattleRules: 'BattleRules战斗规则配置表.xlsx',
  Buff: 'Buff配置表.xlsx',
  ContextRule: 'ContextRule上下文规则配置表.xlsx',
  Encounter: 'Encounter战斗遭遇配置表.xlsx',
  Modifier: 'Modifier属性修改器配置表.xlsx',
  ReactionRule: 'ReactionRule反应规则配置表.xlsx',
  Relic: 'Relic遗物配置表.xlsx',
  Spawn: 'Spawn出场配置表.xlsx',
  Status: 'Status状态配置表.xlsx',
};
const schema = await fs.readFile(path.join(projectRoot, 'Content/Battle/Schemas/battle.xml'), 'utf8');
const fieldMap = new Map([...schema.matchAll(/<bean name="([^"]+)"[^>]*>([\s\S]*?)<\/bean>/g)]
  .map(match => [match[1], [...match[2].matchAll(/<var name="([^"]+)" type="([^"]+)"/g)].map(field => field[1])]));
const cases = [
  bad('missing-ability', 'Structure', 'MissingReference', 'Actor', 'hero.mage', 'abilities[1]', 'abilities', 'attack,missing.ability'),
  bad('missing-status', 'Structure', 'MissingReference', 'Ability', 'poison', 'effects[0].statusId', 'effects', 'ApplyStatus,missing.status,1'),
  bad('missing-buff', 'Structure', 'MissingReference', 'Ability', 'burn', 'effects[0].buffId', 'effects', 'ApplyBuff,missing.buff,1'),
  bad('missing-remove-buff', 'Structure', 'MissingReference', 'Ability', 'remove.fury', 'effects[0].buffId', 'effects', 'RemoveBuff,missing.buff,"",""'),
  bad('empty-remove-selector', 'Adapter', 'InvalidBuffSelector', 'Ability', 'remove.fury', 'effects[0]', 'effects', 'RemoveBuff,"","",""'),
  bad('remove-buff-shape', 'Structure', 'InvalidBeanShape', 'Ability', 'remove.fury', 'effects[0]', 'effects', 'RemoveBuff,sample.fury'),
  bad('empty-template', 'Structure', 'MissingReference', 'Spawn', 'demo.h02', 'templateId', 'templateId', ''),
  bad('unknown-effect', 'Structure', 'UnknownBean', 'Ability', 'bolt', 'effects[0].$type', 'effects', 'ScriptEffect,10'),
  bad('effect-shape', 'Structure', 'InvalidBeanShape', 'Ability', 'bolt', 'effects[0]', 'effects', 'DirectDamage,10,20'),
  bad('effect-scalar', 'Structure', 'InvalidScalar', 'Ability', 'bolt', 'effects[0].amount', 'effects', 'DirectDamage,not-an-int'),
  bad('integer-overflow', 'Structure', 'InvalidScalar', 'Actor', 'hero.front', 'attack', 'attack', 2147483648),
  bad('invalid-enum', 'Structure', 'InvalidEnum', 'Ability', 'bolt', 'targetKind', 'targetKind', 'NoSuchTarget'),
  bad('negative-status-interval', 'Adapter', 'InvalidAt', 'Status', 'sample.poison', 'intervalAt', 'intervalAt', -1),
  bad('negative-buff-interval', 'Adapter', 'InvalidAt', 'Buff', 'sample.burn', 'intervalAt', 'intervalAt', -1),
  bad('invalid-probability', 'Adapter', 'InvalidBasisPoints', 'ReactionRule', 'sample.crit.burn', 'probabilityBp', 'probabilityBp', 10001),
  bad('invalid-condition-bp', 'Adapter', 'InvalidBasisPoints', 'ReactionRule', 'sample.heal.on.hit', 'condition.thresholdBp', 'condition', 'ResourceThreshold,Hp,-1,Owner,After'),
  bad('unknown-condition', 'Structure', 'UnknownBean', 'ContextRule', 'sample.burn.multiplier', 'condition.children[1].$type', 'condition', 'All,Always,ScriptCondition,}'),
  bad('condition-shape', 'Structure', 'InvalidBeanShape', 'ContextRule', 'sample.burn.multiplier', 'condition.children', 'condition', 'All,Always'),
  bad('condition-scalar', 'Structure', 'InvalidScalar', 'ContextRule', 'sample.burn.multiplier', 'condition.children[0].thresholdBp', 'condition', 'All,ResourceThreshold,Hp,not-an-int,Target,Before,}'),
  bad('missing-modifier', 'Structure', 'MissingReference', 'Buff', 'sample.fury', 'mods[0]', 'mods', 'missing.modifier'),
  bad('unsupported-effect', 'Adapter', 'UnsupportedEffectKind', 'Ability', 'bolt', 'effects[0].$type', 'effects', 'UnsupportedEffect,script'),
  bad('shared-layer-pool', 'Adapter', 'UnsupportedMergeScope', 'Buff', 'sample.fury', 'mergeScope', 'mergeScope', 'SharedAcrossSources'),
  bad('unsupported-condition', 'Adapter', 'UnsupportedCondition', 'ContextRule', 'sample.burn.multiplier', 'condition.$type', 'condition', 'EventAmount,1'),
  bad('unsupported-any', 'Adapter', 'UnsupportedCondition', 'ContextRule', 'sample.burn.multiplier', 'condition.$type', 'condition', 'Any,Always,HasTag,burning,Target,Before,}'),
  bad('unsupported-not', 'Adapter', 'UnsupportedCondition', 'ContextRule', 'sample.burn.multiplier', 'condition.$type', 'condition', 'Not,Always'),
  bad('unsupported-relic-entry', 'Adapter', 'UnsupportedRelicOnEnter', 'Relic', 'ember.charm.1', 'onEnter', 'onEnter', 'DirectDamage,1'),
  bad('unsupported-heal-context', 'Adapter', 'UnsupportedContextRule', 'ContextRule', 'sample.burn.multiplier', 'healBp', 'healBp', 15000),
  bad('invalid-unit', 'Adapter', 'InvalidUnit', 'Modifier', 'movement.flat.1m', 'unit', 'unit', 'Integer'),
  {
    id: 'dependency-cycle', stage: 'Adapter', code: 'DependencyCycle', table: 'Modifier', record: 'attack.flat.10', field: 'sourceAttribute',
    edits: [['Modifier', 'attack.flat.10', 'unit', 'Derived'], ['Modifier', 'attack.flat.10', 'value', 0],
      ['Modifier', 'attack.flat.10', 'sourceAttribute', 'Defense'], ['Modifier', 'attack.flat.10', 'coefficientBp', 10000]],
  },
  {
    id: 'condition-all', success: true,
    edits: [['ContextRule', 'sample.burn.multiplier', 'condition', 'All,HasTag,burning,Target,Before,ResourceThreshold,Hp,10000,Target,Before,}']],
  },
  ...['remove-buff-sources', 'remove-buff-source-only'].map(id => ({
    id, success: true, copy: ['Ability', 'fury', 'fury.second'],
    edits: [['Actor', 'hero.mage', 'abilities', 'attack,defend,wait,fireball,bolt,heal,poison,fury,burn,vigor,remove.fury,remove.empowered,remove.fury.source,fury.second'],
      ...(id === 'remove-buff-source-only' ? [['Ability', 'remove.fury.source', 'effects', 'RemoveBuff,"","",0:1:24:fury']] : [])],
  })),
  {
    id: 'designer-copy', success: true,
    copy: ['Ability', 'bolt', 'bolt.designer'],
    edits: [['Ability', 'bolt.designer', 'name', '设计师复制直伤弹'], ['Ability', 'bolt.designer', 'effects', 'DirectDamage,13'],
      ['Actor', 'hero.mage', 'abilities', 'attack,defend,wait,fireball,bolt,heal,poison,fury,burn,vigor,bolt.designer']],
  },
];

for (const item of cases.filter(item => !process.argv[2] || item.id === process.argv[2])) {
  const destination = path.join(fixtureRoot, item.id);
  await fs.mkdir(destination, { recursive: true });
  const tables = [...new Set([...item.edits.map(edit => edit[0]), ...(item.copy ? [item.copy[0]] : [])])];
  for (const table of tables) {
    const workbook = await SpreadsheetFile.importXlsx(await FileBlob.load(path.join(sourceRoot, workbookNames[table])));
    const sheet = workbook.worksheets.getItem(table);
    const recordBean = table === 'BattleRules' ? 'RulesRecord' : `${table}Record`;
    const fields = fieldMap.get(recordBean);
    const width = fields.length + 1;
    let matrix = sheet.getRange(`A1:${columnName(width)}40`).values;
    if (item.copy?.[0] === table) {
      const sourceIndex = matrix.findIndex(row => row[1] === item.copy[1]);
      const lastIndex = matrix.reduce((last, row, index) => row[1] ? index : last, 2);
      const nextRow = lastIndex + 2;
      sheet.getRange(`A${nextRow}:${columnName(width)}${nextRow}`).copyFrom(
        sheet.getRange(`A${sourceIndex + 1}:${columnName(width)}${sourceIndex + 1}`), 'all');
      sheet.getRange(`B${nextRow}`).values = [[item.copy[2]]];
      matrix = sheet.getRange(`A1:${columnName(width)}40`).values;
    }
    for (const [editTable, record, field, value] of item.edits.filter(edit => edit[0] === table)) {
      const row = matrix.findIndex(values => values[1] === record) + 1;
      const column = fields.indexOf(field) + 2;
      if (!row || column < 2 || editTable !== table) {
        throw new Error(`找不到编辑坐标 ${table}/${record}/${field}`);
      }
      const cell = `${columnName(column)}${row}`;
      sheet.getRange(cell).values = [[value]];
      if (item.table === table && item.record === record && item.field.split(/[.[]/, 1)[0] === field) {
        item.cell = cell;
      }
    }
    workbook.recalculate();
    const output = await SpreadsheetFile.exportXlsx(workbook);
    const outputPath = path.join(destination, workbookNames[table]);
    await output.save(outputPath);
    await fs.rm(`${outputPath}.inspect.ndjson`, { force: true });
    if (item.id === 'designer-copy' && table === 'Ability') {
      const preview = await workbook.render({ sheetName: table, range: 'K8:P13', scale: 1.5, format: 'png' });
      await fs.writeFile(path.join(projectRoot, 'Tools/BattleContent/.cache/previews/designer-copy.png'),
        new Uint8Array(await preview.arrayBuffer()));
    }
  }
  console.log(`fixture ${item.id}`);
}
const manifestPath = path.join(fixtureRoot, 'cases.json');
const saved = process.argv[2] ? JSON.parse(await fs.readFile(manifestPath, 'utf8')) : [];
const selected = cases.filter(item => !process.argv[2] || item.id === process.argv[2]);
const manifest = [...saved.filter(item => !selected.some(update => update.id === item.id)), ...selected];
await fs.writeFile(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`);

function bad(id, stage, code, table, record, field, editField, value) {
  return { id, stage, code, table, record, field, edits: [[table, record, editField, value]] };
}

function columnName(column) {
  let text = '';
  for (let index = column; index > 0; index = Math.floor((index - 1) / 26)) {
    text = String.fromCharCode(65 + (index - 1) % 26) + text;
  }
  return text;
}
