const Module = require('module');
const origReq = Module.prototype.require;
Module.prototype.require = function(id) {
    return origReq.call(this, id === 'protobuf' ? 'protobufjs' : id);
};

const fs = require('fs');
const netDefine = require('./NetDefine.js');
const protoRoot = require('./Protocol.js');

const allIds = {};
const categories = [
    netDefine.EPushMessageId,
    netDefine.ENotifyMessageId,
    netDefine.ERequestMessageId,
    netDefine.EResponseMessageId
];

for (const cat of categories) {
    if (!cat) continue;
    for (const [key, val] of Object.entries(cat)) {
        if (typeof val === 'number') {
            allIds[key] = val;
        }
    }
}

const sortedEntries = Object.entries(allIds).sort((a, b) => a[1] - b[1]);
let csContent = `namespace Protocol;\n\npublic enum MessageId : ushort\n{\n`;
for (const [name, id] of sortedEntries) {
    csContent += `    ${name} = ${id},\n`;
}
csContent += `}\n`;

fs.writeFileSync('MessageId.cs', csContent);
console.log(`Сгенерирован MessageId.cs (${sortedEntries.length} пакетов)`);

function parseNamespace(obj, prefix = '') {
    let protoOut = '';
    for (const [name, item] of Object.entries(obj)) {
        if (typeof item === 'object' && item !== null && !item.encode) {
            protoOut += `enum ${prefix}${name} {\n`;
            for (const [eKey, eVal] of Object.entries(item)) {
                if (typeof eVal === 'number') {
                    protoOut += `  ${eKey} = ${eVal};\n`;
                }
            }
            protoOut += `}\n\n`;
        } else if (typeof item === 'function' && item.decode) {
            const src = item.decode.toString();
            const fieldRegex = /case\s+(\d+):\s*m\.(\w+)\s*=\s*([^;]+);/g;
            let match;
            const fields = [];
            while ((match = fieldRegex.exec(src)) !== null) {
                const tag = match[1];
                const fieldName = match[2];
                const decoder = match[3];
                let type = 'int32';
                let repeated = decoder.includes('.push(') ? 'repeated ' : '';

                if (decoder.includes('.string()')) type = 'string';
                else if (decoder.includes('.bool()')) type = 'bool';
                else if (decoder.includes('.float()')) type = 'float';
                else if (decoder.includes('.double()')) type = 'double';
                else if (decoder.includes('.bytes()')) type = 'bytes';
                else if (decoder.includes('.int64()')) type = 'int64';
                else if (decoder.includes('.uint64()')) type = 'uint64';
                else if (decoder.includes('.uint32()')) type = 'uint32';
                else if (decoder.includes('.sint32()')) type = 'sint32';
                else if (decoder.includes('.sint64()')) type = 'sint64';
                else if (decoder.includes('.Protocol.')) {
                    const subMatch = decoder.match(/Protocol\.([\w.]+)\.decode/);
                    if (subMatch) type = subMatch[1].replace(/\./g, '_');
                }
                fields.push(`  ${repeated}${type} ${fieldName} = ${tag};`);
            }
            const fullName = `${prefix}${name}`;
            const msgIdComment = allIds[name] ? ` // MessageId: ${allIds[name]}` : '';
            protoOut += `message ${fullName} {${msgIdComment}\n${fields.join('\n')}\n}\n\n`;
        }
    }
    return protoOut;
}

const akiProto = protoRoot.Aki.Protocol;
let protoFile = `syntax = "proto3";\noption csharp_namespace = "Protocol";\n\n`;
protoFile += parseNamespace(akiProto);
if (akiProto.Ai) {
    protoFile += parseNamespace(akiProto.Ai, 'Ai_');
}

fs.writeFileSync('message.proto', protoFile);
console.log('Сгенерирован message.proto');
