# Porównanie dwóch wersji RSSBalancer.dll metoda po metodzie (znormalizowane IL).
# Użycie: python3 ilcmp.py stary.dll nowy.dll [--show NAZWA]
# Tokeny zamieniane na nazwy, numery w nazwach generowanych przez kompilator (<X>b__12_0, DisplayClass) wycinane,
# więc samo przeniesienie metody do innego pliku (partial) daje identyczny wynik.
import dnfile, struct, sys, re, collections

# rozmiary operandów: 0 brak, 1/2/4/8 bajty, 'T' token(4), 'S' switch
OP1 = {}
for o in range(0x00, 0x100): OP1[o] = 0
for o in (0x0E, 0x0F, 0x10, 0x11, 0x12, 0x13, 0x1F, 0x2B, 0x2C, 0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0xDE): OP1[o] = 1
for o in (0x20, 0x38, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0xDD): OP1[o] = 4
OP1[0x21] = 8; OP1[0x22] = 4; OP1[0x23] = 8; OP1[0x45] = 'S'
for o in (0x27, 0x28, 0x29, 0x6F, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75, 0x79, 0x7B, 0x7C, 0x7D, 0x7E, 0x7F, 0x80, 0x81, 0x8C, 0x8D, 0x8F, 0xA3, 0xA4, 0xA5, 0xC2, 0xC6, 0xD0): OP1[o] = 'T'
OP2 = {0x00: 0, 0x01: 0, 0x02: 0, 0x03: 0, 0x04: 0, 0x05: 0, 0x06: 'T', 0x07: 'T', 0x09: 2, 0x0A: 2, 0x0B: 2, 0x0C: 2, 0x0D: 2, 0x0E: 2,
       0x0F: 0, 0x11: 0, 0x12: 1, 0x13: 0, 0x14: 0, 0x15: 'T', 0x16: 'T', 0x17: 0, 0x18: 0, 0x19: 1, 0x1A: 0, 0x1C: 'T', 0x1D: 0, 0x1E: 0}
BR1 = set(range(0x2B, 0x38)) | {0xDE}
BR4 = set(range(0x38, 0x45)) | {0xDD}

GEN = re.compile(r'<([^>]*)>([a-zA-Z_]*)__\d+(_\d+)?|<>c__DisplayClass\d+_\d+|__\d+')

def norm(s): return GEN.sub(lambda m: '<' + (m.group(1) or '') + '>' + (m.group(2) or '') + '__N' if m.group(0).startswith('<') and not m.group(0).startswith('<>c__') else ('<>c__DisplayClassN' if m.group(0).startswith('<>c__') else '__N'), s)

class Asm:
    def __init__(self, path):
        self.pe = dnfile.dnPE(path); md = self.pe.net.mdtables; self.md = md
        self.types = md.TypeDef.rows; self.meths = md.MethodDef.rows
        self.owner = {}; self.fowner = {}
        nest = {}
        if md.NestedClass:
            for r in md.NestedClass.rows: nest[r.NestedClass.row_index] = r.EnclosingClass.row_index
        def tname(i):
            t = self.types[i - 1]; n = (str(t.TypeNamespace) + '.' if str(t.TypeNamespace) else '') + str(t.TypeName)
            return tname(nest[i]) + '/' + str(t.TypeName) if i in nest else n
        self.tname = {i: norm(tname(i)) for i in range(1, len(self.types) + 1)}
        for ti, t in enumerate(self.types, 1):
            for m in t.MethodList: self.owner[m.row_index] = ti
            for f in t.FieldList: self.fowner[f.row_index] = ti
        # nazwy parametrów (dla rozróżnienia przeciążeń)
        self.params = collections.defaultdict(list)
        for mi, m in enumerate(self.meths, 1):
            try:
                for p in m.ParamList: self.params[mi].append(str(p.row.Name))
            except Exception: pass

    def mkey(self, mi):
        m = self.meths[mi - 1]
        return self.tname.get(self.owner.get(mi), '?') + '::' + norm(str(m.Name)) + '(' + ','.join(self.params[mi]) + ')'

    def tok(self, t):
        tbl, idx = t >> 24, t & 0xFFFFFF
        md = self.md
        try:
            if tbl == 0x06: return 'M:' + self.mkey(idx)
            if tbl == 0x04: return 'F:' + self.tname.get(self.fowner.get(idx), '?') + '::' + norm(str(md.Field.rows[idx - 1].Name))
            if tbl == 0x02: return 'T:' + self.tname.get(idx, '?')
            if tbl == 0x01:
                r = md.TypeRef.rows[idx - 1]; return 'TR:' + str(r.TypeNamespace) + '.' + str(r.TypeName)
            if tbl == 0x0A:
                r = md.MemberRef.rows[idx - 1]; c = r.Class.row
                cn = norm(str(getattr(c, 'TypeName', None) or getattr(c, 'Name', None) or '?'))
                if c.__class__.__name__.startswith('TypeSpec'): cn = 'spec'
                sig = bytes(r.Signature.raw_data if hasattr(r.Signature, 'raw_data') else b'')
                return 'MR:' + cn + '.' + str(r.Name) + '/' + sig[1:3].hex()
            if tbl == 0x1B: return 'TS'
            if tbl == 0x2B:
                r = md.MethodSpec.rows[idx - 1]; return 'MS:' + str(getattr(r.Method.row, 'Name', '?'))
            if tbl == 0x70: return 'S:' + repr(self.pe.net.user_strings.get(idx).value)
            if tbl == 0x11: return 'SIG'
        except Exception as e:
            return 'ERR%x' % t
        return 'X%x' % tbl

    def body(self, mi):
        m = self.meths[mi - 1]
        if not m.Rva: return None
        pe = self.pe; off = pe.get_offset_from_rva(m.Rva); b = pe.__data__
        h = b[off]
        if h & 3 == 2: code = b[off + 1: off + 1 + (h >> 2)]
        else:
            size = struct.unpack_from('<I', b, off + 4)[0]; code = b[off + 12: off + 12 + size]
        out = []; i = 0; n = len(code)
        while i < n:
            op = code[i]; i += 1
            if op == 0xFE:
                op2 = code[i]; i += 1; kind = OP2.get(op2, 0); name = 'FE%02X' % op2
            else:
                kind = OP1[op]; name = '%02X' % op
            if kind == 'T':
                out.append(name + ' ' + self.tok(struct.unpack_from('<I', code, i)[0])); i += 4
            elif kind == 'S':
                cnt = struct.unpack_from('<I', code, i)[0]; i += 4
                tg = struct.unpack_from('<%di' % cnt, code, i); i += 4 * cnt
                out.append(name + ' switch' + str(list(tg)))
            elif kind:
                v = code[i:i + kind]; i += kind
                out.append(name + ' ' + v.hex())
            else:
                out.append(name)
        return out

    def fields(self):
        return set(self.tname.get(self.fowner.get(i), '?') + '::' + norm(str(f.Name)) for i, f in enumerate(self.md.Field.rows, 1))

    def all(self):
        d = {}
        for mi in range(1, len(self.meths) + 1):
            k = self.mkey(mi)
            while k in d: k += "'"
            d[k] = self.body(mi)
        return d

if __name__ == '__main__':
    A = Asm(sys.argv[1]); B = Asm(sys.argv[2]); a = A.all(); b = B.all()
    fa, fb = A.fields(), B.fields()
    print('pola: usunięte %d, dodane %d' % (len(fa - fb), len(fb - fa)))
    for k in sorted(fa - fb): print('  -pole ' + k)
    for k in sorted(fb - fa): print('  +pole ' + k)
    show = sys.argv[sys.argv.index('--show') + 1] if '--show' in sys.argv else None
    gone = sorted(set(a) - set(b)); new = sorted(set(b) - set(a))
    diff = sorted(k for k in set(a) & set(b) if a[k] != b[k])
    # konstruktory: inicjalizatory pól z różnych plików partial mogą zmienić kolejność – to nie jest zmiana
    reord = [k for k in diff if ('::.ctor(' in k or '::.cctor(' in k) and a[k] and b[k] and sorted(a[k]) == sorted(b[k])]
    changed = [k for k in diff if k not in reord]
    print('metody: stare %d, nowe %d, usunięte %d, dodane %d, zmienione %d, przestawione inicjalizatory %d, identyczne %d' % (len(a), len(b), len(gone), len(new), len(changed), len(reord), len(set(a) & set(b)) - len(diff)))
    for k in gone: print('  - ' + k)
    for k in new: print('  + ' + k)
    for k in changed: print('  ~ ' + k)
    if show:
        import difflib
        for k in changed:
            if show in k:
                print('\n=== ' + k)
                for l in difflib.unified_diff(a[k], b[k], lineterm='', n=2): print('   ' + l)
