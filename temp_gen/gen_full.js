const Module = require('module');
const origReq = Module.prototype.require;
Module.prototype.require = function(id) {
    return origReq.call(this, id === 'protobuf' ? 'protobufjs' : id);
};

const fs = require('fs');
const netDefine = require('./NetDefine.js');
const protoRoot = require('./Protocol.js');

const allIds = {};
for (const cat of [netDefine.EPushMessageId, netDefine.ENotifyMessageId, netDefine.ERequestMessageId, netDefine.EResponseMessageId]) {
    if (!cat) continue;
    for (const [key, val] of Object.entries(cat)) {
        if (typeof val === 'number') allIds[key] = val;
    }
}

function parseNamespace(obj, prefix = '') {
    let protoOut = '';
    for (const [name, item] of Object.entries(obj)) {
        if (typeof item === 'object' && item !== null && !item.encode) {
            const entries = Object.entries(item).filter(([, v]) => typeof v === 'number');
            if (entries.length === 0) continue;
            const enumName = `${prefix}${name}`;
            protoOut += `enum ${enumName} {\n`;
            for (const [eKey, eVal] of entries) {
                protoOut += `  ${enumName}_${eKey} = ${eVal};\n`;
            }
            protoOut += `}\n\n`;
        } else if (typeof item === 'function' && item.decode) {
            const src = item.decode.toString();
            const varMatch = src.match(/(\w+)\s*=\s*new\s+\$root/);
            const vName = varMatch ? varMatch[1] : 'r';

            const caseBlocks = src.split(/case\s+(\d+):/);
            const fields = [];
            for (let i = 1; i < caseBlocks.length; i += 2) {
                const tag = caseBlocks[i];
                const body = caseBlocks[i + 1].split(/\bbreak\b|\bdefault:/)[0];
                const assignRegex = new RegExp(`\\b${vName}\\.(\\w+)\\s*(?:\\.push\\(|=)`);
                const assignMatch = body.match(assignRegex);
                if (!assignMatch) continue;

                const fieldName = assignMatch[1];
                let type = 'int32';
                let repeated = body.includes('.push(') ? 'repeated ' : '';

                if (body.includes('.decode(')) {
                    const subMatch = body.match(/Protocol\.([\w.]+)\.decode\(/);
                    if (subMatch) {
                        type = subMatch[1].replace(/\./g, '_');
                    } else {
                        const fallbackMatch = body.match(/([A-Za-z0-9_]+)\.decode\(/);
                        if (fallbackMatch) type = fallbackMatch[1];
                    }
                }
                else if (body.includes('.string()')) type = 'string';
                else if (body.includes('.bool()')) type = 'bool';
                else if (body.includes('.float()')) type = 'float';
                else if (body.includes('.double()')) type = 'double';
                else if (body.includes('.bytes()')) type = 'bytes';
                else if (body.includes('.int64()')) type = 'int64';
                else if (body.includes('.uint64()')) type = 'uint64';
                else if (body.includes('.uint32()')) type = 'uint32';
                else if (body.includes('.sint32()')) type = 'sint32';
                else if (body.includes('.sint64()')) type = 'sint64';
                fields.push(`  ${repeated}${type} ${fieldName} = ${tag};`);
            }
            const fullName = `${prefix}${name}`;
            const msgIdComment = allIds[name] ? ` // MessageId: ${allIds[name]}` : '';

            if ((fullName === 'CombatRequestData' || fullName === 'CombatResponseData') && fields.length > 0) {
                const outer = fields.filter(f => /\b(CombatCommon|RequestId)\b/.test(f));
                const inner = fields.filter(f => !/\b(CombatCommon|RequestId)\b/.test(f)).map(f => '  ' + f);
                protoOut += `message ${fullName} {${msgIdComment}\n${outer.join('\n')}\n  oneof message {\n${inner.join('\n')}\n  }\n}\n\n`;
            } else {
                protoOut += `message ${fullName} {${msgIdComment}\n${fields.join('\n')}\n}\n\n`;
            }
        }
    }
    return protoOut;
}

const akiProto = protoRoot.Aki.Protocol;
let protoFile = `syntax = "proto3";\noption csharp_namespace = "Protocol";\n\n`;
protoFile += parseNamespace(akiProto);
if (akiProto.Ai) protoFile += parseNamespace(akiProto.Ai, 'Ai_');

fs.writeFileSync('Protocol/message.proto', protoFile);
console.log('Готово! Вложенные типы и Combat oneof обновлены.');

