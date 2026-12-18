using System.Text;

namespace Game.Shared
{
    /// <summary>
    /// The name a player types for themselves (GAME_DESIGN.md §4.7): what is allowed, and how it
    /// travels. A name is cleaned the same way where it is typed and where the server receives
    /// it. It goes over the wire and sits on the avatar as three numbers (24 bytes of UTF-8),
    /// because only built-in types replicate reliably here (see <see cref="MatchState"/>).
    /// </summary>
    public static class PlayerNameRules
    {
        public const int MaxLength = 16;
        private const int MaxBytes = 24;

        /// <summary>
        /// What a typed name becomes: no line breaks or control characters, no angle brackets
        /// (the labels that show it read rich text), single spaces, trimmed, at most
        /// <see cref="MaxLength"/> characters and 24 bytes. Empty when nothing usable is left.
        /// </summary>
        public static string Clean(string typed)
        {
            if (string.IsNullOrEmpty(typed)) return "";
            var sb = new StringBuilder(typed.Length);
            var space = true; // swallows leading spaces
            foreach (var c in typed)
            {
                if (char.IsControl(c) || c == '<' || c == '>' || char.IsSurrogate(c)) continue;
                if (char.IsWhiteSpace(c))
                {
                    if (!space) sb.Append(' ');
                    space = true;
                    continue;
                }
                sb.Append(c);
                space = false;
            }
            var name = sb.ToString().TrimEnd();
            if (name.Length > MaxLength) name = name.Substring(0, MaxLength).TrimEnd();
            // Letters outside ASCII take two or three bytes each: drop from the end until it fits.
            while (name.Length > 0 && Encoding.UTF8.GetByteCount(name) > MaxBytes) name = name.Substring(0, name.Length - 1).TrimEnd();
            return name;
        }

        /// <summary>A cleaned name as three numbers; all zero for no name.</summary>
        public static void Encode(string name, out ulong a, out ulong b, out ulong c)
        {
            var bytes = new byte[MaxBytes];
            var clean = Clean(name);
            if (clean.Length > 0) Encoding.UTF8.GetBytes(clean, 0, clean.Length, bytes, 0);
            a = System.BitConverter.ToUInt64(bytes, 0);
            b = System.BitConverter.ToUInt64(bytes, 8);
            c = System.BitConverter.ToUInt64(bytes, 16);
            if (!System.BitConverter.IsLittleEndian) { a = Swap(a); b = Swap(b); c = Swap(c); }
        }

        /// <summary>The name three numbers stand for, cleaned again (they may come from anybody); empty for none.</summary>
        public static string Decode(ulong a, ulong b, ulong c)
        {
            if (a == 0 && b == 0 && c == 0) return "";
            var bytes = new byte[MaxBytes];
            Write(bytes, 0, a);
            Write(bytes, 8, b);
            Write(bytes, 16, c);
            var length = MaxBytes;
            while (length > 0 && bytes[length - 1] == 0) length--;
            return Clean(Encoding.UTF8.GetString(bytes, 0, length).Replace("�", ""));
        }

        private static void Write(byte[] into, int at, ulong value)
        {
            for (var i = 0; i < 8; i++) into[at + i] = (byte)(value >> (8 * i));
        }

        private static ulong Swap(ulong v)
        {
            ulong r = 0;
            for (var i = 0; i < 8; i++) r |= ((v >> (8 * i)) & 0xFF) << (8 * (7 - i));
            return r;
        }
    }
}
