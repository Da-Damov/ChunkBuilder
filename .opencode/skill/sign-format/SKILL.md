---
name: sign-format
description: Двоичный формат файла Sign Block Story — константы, парсер, билдер, 7-битная длина строки, round-trip gate. Грузить только на этапе 6 (Sign) и при правке парсера.
---

# Sign

Координаты мира X Y Z (не HUD). Порт на C# без изменения байтов. Константы дословно.
Gate: Build(Parse(file)) == file побайтно → CanRewrite=true.
Gate не пройден → файл не менять; только сырое копирование (если в целевом мире Sign нет) +
отчёт о первом расхождении (offset, expected, actual, windowHex ≤64 байта).
Экспорт: signs.json — только записи выбранных чанков (>>5); сырой Sign целиком как резерв.
Импорт: сдвиг offset×32, дедуп по координатам, коллизия skip|overwrite.
Cut: удаление записей области — только при CanRewrite=true.

```python
import struct, io

_S_HEADER = bytes.fromhex("0001000000ffffffff0100000000000000")
_S_LIB1 = bytes.fromhex(
    "0c0200000046417373656d626c792d4353686172702c2056657273696f6e3d"
    "302e302e302e302c2043756c747572653d6e65757472616c2c205075626c69"
    "634b6579546f6b656e3d6e756c6c")
_S_LIST = bytes.fromhex(
    "0401000000"
    "7f53797374656d2e436f6c6c656374696f6e732e47656e657269632e4c6973"
    "7460315b5b5369676e4e616d65732b5369676e446174612c20417373656d62"
    "6c792d4353686172702c2056657273696f6e3d302e302e302e302c2043756c"
    "747572653d6e65757472616c2c205075626c69634b6579546f6b656e3d6e75"
    "6c6c5d5d"
    "03000000065f6974656d73055f73697a65085f76657273696f6e"
    "040000145369676e4e616d65732b5369676e446174615b5d020000000808")
_S_ITEMS_REF = bytes.fromhex("0903000000")
_S_ARR_HDR = bytes.fromhex("07030000000001000000")
_S_ARR_TYPE = bytes.fromhex("04125369676e4e616d65732b5369676e4461746102000000")
_S_LIB2 = bytes.fromhex(
    "0c0500000049426c6f636b73746572732e4d6174684c69622c2056657273696f6e3d"
    "312e302e302e302c2043756c747572653d6e65757472616c2c205075626c69"
    "634b6579546f6b656e3d6e756c6c")
_SD_TYPE = bytes.fromhex(
    "125369676e4e616d65732b5369676e44617461"
    "0200000008706f736974696f6e0474657874"
    "04011b426c6f636b73746572732e4d6174684c69622e566563746f723369"
    "05000000")
_V3_TYPE = bytes.fromhex(
    "1b426c6f636b73746572732e4d6174684c69622e566563746f723369"
    "0300000001580159015a000000080808")
_M1 = bytes.fromhex("02000000")
_M2 = bytes.fromhex("05000000")

def sign_encode_string(s):
    b = s.encode("utf-8"); n = len(b); out = bytearray()
    while n >= 128:
        out.append((n & 127) | 128); n >>= 7
    out.append(n); out.extend(b)
    return bytes(out)

def build_sign_file(signs):            # [(x, y, z, text)]
    n = len(signs); capacity = 4
    while capacity < n: capacity <<= 1
    buf = io.BytesIO()
    buf.write(_S_HEADER); buf.write(_S_LIB1); buf.write(_S_LIST); buf.write(_S_ITEMS_REF)
    buf.write(struct.pack("<i", n)); buf.write(struct.pack("<i", n + 2))
    buf.write(_S_ARR_HDR); buf.write(struct.pack("<i", capacity)); buf.write(_S_ARR_TYPE)
    for i in range(n):
        buf.write(b"\x09"); buf.write(struct.pack("<i", 10 + i * 3))
    rem = capacity - n
    if rem > 0:
        if rem <= 255: buf.write(b"\x0d"); buf.write(struct.pack("<B", rem))
        else: buf.write(b"\x0e"); buf.write(struct.pack("<i", rem))
    buf.write(_S_LIB2)
    for i, (x, y, z, text) in enumerate(signs):
        sid = 10 + i * 3
        buf.write(b"\x05"); buf.write(struct.pack("<i", sid)); buf.write(_SD_TYPE); buf.write(_M1)
        buf.write(b"\x05"); buf.write(struct.pack("<i", sid + 1)); buf.write(_V3_TYPE); buf.write(_M2)
        buf.write(struct.pack("<iii", x, y, z))
        buf.write(b"\x06"); buf.write(struct.pack("<i", sid + 2)); buf.write(sign_encode_string(text))
    buf.write(b"\x0b")
    return buf.getvalue()

def read_7bit_length(data, pos):
    length = shift = 0
    while True:
        b = data[pos]; pos += 1
        length |= (b & 127) << shift
        if not (b & 128): break
        shift += 7
    return length, pos

def parse_sign_file(data):             # надёжен для файлов, собранных build_sign_file
    signs = []; marker = _V3_TYPE + _M2; start = 0
    while True:
        idx = data.find(marker, start)
        if idx == -1: break
        pos = idx + len(marker)
        x, y, z = struct.unpack_from("<iii", data, pos); pos += 12
        if data[pos] != 0x06:
            start = pos; continue
        pos += 5                       # 0x06 + int32 text_obj_id
        text_len, pos = read_7bit_length(data, pos)
        signs.append((x, y, z, data[pos:pos + text_len].decode("utf-8")))
        pos += text_len; start = pos
    return signs
```