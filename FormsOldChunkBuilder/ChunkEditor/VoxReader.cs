using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace ChunkEditor;

public struct Voxel
{
    public int X;
    public int Y;
    public int Z;
    public Color VoxColor;
}

internal static class VoxReader
{
    public static List<Voxel> ReadVox(string path)
    {
        var voxels = new List<Voxel>();
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);

        // Заголовок: "VOX " + версия
        string magic = new string(br.ReadChars(4));
        if (magic != "VOX ") throw new Exception("Неверный формат файла (не VOX)");
        int version = br.ReadInt32();

        int sizeX = 0, sizeY = 0, sizeZ = 0;
        Color[] palette = new Color[256];
        var rawVoxels = new List<(int x, int y, int z, int colorIndex)>();

        // Читаем chunks
        while (fs.Position < fs.Length)
        {
            string chunkId = new string(br.ReadChars(4));
            int chunkSize = br.ReadInt32();
            int childChunksSize = br.ReadInt32();
            long chunkStart = fs.Position;

            switch (chunkId)
            {
                case "SIZE":
                    sizeX = br.ReadInt32();
                    sizeY = br.ReadInt32();
                    sizeZ = br.ReadInt32();
                    break;

                case "XYZI":
                    int numVoxels = br.ReadInt32();
                    for (int i = 0; i < numVoxels; i++)
                    {
                        byte x = br.ReadByte();
                        byte y = br.ReadByte();
                        byte z = br.ReadByte();
                        byte colorIndex = br.ReadByte();
                        rawVoxels.Add((x, y, z, colorIndex));
                    }
                    break;

                case "RGBA":
                    for (int i = 0; i < 256; i++)
                    {
                        byte r = br.ReadByte();
                        byte g = br.ReadByte();
                        byte b = br.ReadByte();
                        byte a = br.ReadByte();
                        palette[i] = Color.FromArgb(a, r, g, b);
                    }
                    break;
            }

            // Переходим к следующему chunk
            fs.Position = chunkStart + chunkSize;
        }

        // Если палитра не загружена — используем стандартную MagicaVoxel палитру
        if (palette[1].IsEmpty) LoadDefaultPalette(palette);

        // Собираем воксели
        foreach (var (x, y, z, colorIndex) in rawVoxels)
        {
            if (colorIndex == 0) continue; // 0 = пустой
            if (colorIndex >= 256) continue;
            voxels.Add(new Voxel { X = x, Y = y, Z = z, VoxColor = palette[colorIndex] });
        }

        return voxels;
    }

    static void LoadDefaultPalette(Color[] palette)
    {
        // Стандартная палитра MagicaVoxel (первые 256 цветов)
        // Упрощённая версия — основные цвета
        palette[1] = Color.FromArgb(255, 255, 255, 255); // белый
        palette[2] = Color.FromArgb(255, 255, 255, 204);
        palette[3] = Color.FromArgb(255, 255, 255, 153);
        palette[4] = Color.FromArgb(255, 255, 255, 102);
        palette[5] = Color.FromArgb(255, 255, 255, 51);
        palette[6] = Color.FromArgb(255, 255, 255, 0);
        palette[7] = Color.FromArgb(255, 255, 204, 255);
        palette[8] = Color.FromArgb(255, 255, 204, 204);
        palette[9] = Color.FromArgb(255, 255, 204, 153);
        palette[10] = Color.FromArgb(255, 255, 204, 102);
        palette[11] = Color.FromArgb(255, 255, 204, 51);
        palette[12] = Color.FromArgb(255, 255, 204, 0);
        palette[13] = Color.FromArgb(255, 255, 153, 255);
        palette[14] = Color.FromArgb(255, 255, 153, 204);
        palette[15] = Color.FromArgb(255, 255, 153, 153);
        palette[16] = Color.FromArgb(255, 255, 153, 102);
        palette[17] = Color.FromArgb(255, 255, 153, 51);
        palette[18] = Color.FromArgb(255, 255, 153, 0);


        palette[19] = Color.FromArgb(255, 255, 102, 255);
        palette[20] = Color.FromArgb(255, 255, 102, 204);
        palette[21] = Color.FromArgb(255, 255, 102, 153);
        palette[22] = Color.FromArgb(255, 255, 102, 102);
        palette[23] = Color.FromArgb(255, 255, 102, 51);
        palette[24] = Color.FromArgb(255, 255, 102, 0);
        palette[25] = Color.FromArgb(255, 255, 51, 255);
        palette[26] = Color.FromArgb(255, 255, 51, 204);
        palette[27] = Color.FromArgb(255, 255, 51, 153);
        palette[28] = Color.FromArgb(255, 255, 51, 102);
        palette[29] = Color.FromArgb(255, 255, 51, 51);
        palette[30] = Color.FromArgb(255, 255, 51, 0);
        palette[31] = Color.FromArgb(255, 255, 0, 255);
        palette[32] = Color.FromArgb(255, 255, 0, 204);
        palette[33] = Color.FromArgb(255, 255, 0, 153);
        palette[34] = Color.FromArgb(255, 255, 0, 102);
        palette[35] = Color.FromArgb(255, 255, 0, 51);
        palette[36] = Color.FromArgb(255, 255, 0, 0);
        palette[37] = Color.FromArgb(255, 204, 255, 255);
        palette[38] = Color.FromArgb(255, 204, 255, 204);
        palette[39] = Color.FromArgb(255, 204, 255, 153);
        palette[40] = Color.FromArgb(255, 204, 255, 102);
        palette[41] = Color.FromArgb(255, 204, 255, 51);
        palette[42] = Color.FromArgb(255, 204, 255, 0);
        palette[43] = Color.FromArgb(255, 204, 204, 255);
        palette[44] = Color.FromArgb(255, 204, 204, 204);
        palette[45] = Color.FromArgb(255, 204, 204, 153);
        palette[46] = Color.FromArgb(255, 204, 204, 102);
        palette[47] = Color.FromArgb(255, 204, 204, 51);
        palette[48] = Color.FromArgb(255, 204, 204, 0);
        palette[49] = Color.FromArgb(255, 204, 153, 255);
        palette[50] = Color.FromArgb(255, 204, 153, 204);
        palette[51] = Color.FromArgb(255, 204, 153, 153);
        palette[52] = Color.FromArgb(255, 204, 153, 102);
        palette[53] = Color.FromArgb(255, 204, 153, 51);
        palette[54] = Color.FromArgb(255, 204, 153, 0);
        palette[55] = Color.FromArgb(255, 204, 102, 255);
        palette[56] = Color.FromArgb(255, 204, 102, 204);
        palette[57] = Color.FromArgb(255, 204, 102, 153);
        palette[58] = Color.FromArgb(255, 204, 102, 102);
        palette[59] = Color.FromArgb(255, 204, 102, 51);
        palette[60] = Color.FromArgb(255, 204, 102, 0);
        palette[61] = Color.FromArgb(255, 204, 51, 255);
        palette[62] = Color.FromArgb(255, 204, 51, 204);
        palette[63] = Color.FromArgb(255, 204, 51, 153);
        palette[64] = Color.FromArgb(255, 204, 51, 102);
        palette[65] = Color.FromArgb(255, 204, 51, 51);
        palette[66] = Color.FromArgb(255, 204, 51, 0);
        palette[67] = Color.FromArgb(255, 204, 0, 255);
        palette[68] = Color.FromArgb(255, 204, 0, 204);
        palette[69] = Color.FromArgb(255, 204, 0, 153);
        palette[70] = Color.FromArgb(255, 204, 0, 102);
        palette[71] = Color.FromArgb(255, 204, 0, 51);
        palette[72] = Color.FromArgb(255, 204, 0, 0);
        palette[73] = Color.FromArgb(255, 153, 255, 255);
        palette[74] = Color.FromArgb(255, 153, 255, 204);
        palette[75] = Color.FromArgb(255, 153, 255, 153);
        palette[76] = Color.FromArgb(255, 153, 255, 102);
        palette[77] = Color.FromArgb(255, 153, 255, 51);
        palette[78] = Color.FromArgb(255, 153, 255, 0);
        palette[79] = Color.FromArgb(255, 153, 204, 255);
        palette[80] = Color.FromArgb(255, 153, 204, 204);
        palette[81] = Color.FromArgb(255, 153, 204, 153);
        palette[82] = Color.FromArgb(255, 153, 204, 102);
        palette[83] = Color.FromArgb(255, 153, 204, 51);
        palette[84] = Color.FromArgb(255, 153, 204, 0);
        palette[85] = Color.FromArgb(255, 153, 153, 255);
        palette[86] = Color.FromArgb(255, 153, 153, 204);
        palette[87] = Color.FromArgb(255, 153, 153, 153);
        palette[88] = Color.FromArgb(255, 153, 153, 102);
        palette[89] = Color.FromArgb(255, 153, 153, 51);
        palette[90] = Color.FromArgb(255, 153, 153, 0);
        palette[91] = Color.FromArgb(255, 153, 102, 255);
        palette[92] = Color.FromArgb(255, 153, 102, 204);
        palette[93] = Color.FromArgb(255, 153, 102, 153);
        palette[94] = Color.FromArgb(255, 153, 102, 102);
        palette[95] = Color.FromArgb(255, 153, 102, 51);
        palette[96] = Color.FromArgb(255, 153, 102, 0);
        palette[97] = Color.FromArgb(255, 153, 51, 255);
        palette[98] = Color.FromArgb(255, 153, 51, 204);
        palette[99] = Color.FromArgb(255, 153, 51, 153);
        palette[100] = Color.FromArgb(255, 153, 51, 102);
        palette[101] = Color.FromArgb(255, 153, 51, 51);
        palette[102] = Color.FromArgb(255, 153, 51, 0);
        palette[103] = Color.FromArgb(255, 153, 0, 255);
        palette[104] = Color.FromArgb(255, 153, 0, 204);
        palette[105] = Color.FromArgb(255, 153, 0, 153);
        palette[106] = Color.FromArgb(255, 153, 0, 102);
        palette[107] = Color.FromArgb(255, 153, 0, 51);
        palette[108] = Color.FromArgb(255, 153, 0, 0);
        palette[109] = Color.FromArgb(255, 102, 255, 255);
        palette[110] = Color.FromArgb(255, 102, 255, 204);
        palette[111] = Color.FromArgb(255, 102, 255, 153);
        palette[112] = Color.FromArgb(255, 102, 255, 102);
        palette[113] = Color.FromArgb(255, 102, 255, 51);
        palette[114] = Color.FromArgb(255, 102, 255, 0);
        palette[115] = Color.FromArgb(255, 102, 204, 255);
        palette[116] = Color.FromArgb(255, 102, 204, 204);
        palette[117] = Color.FromArgb(255, 102, 204, 153);
        palette[118] = Color.FromArgb(255, 102, 204, 102);
        palette[119] = Color.FromArgb(255, 102, 204, 51);
        palette[120] = Color.FromArgb(255, 102, 204, 0);
        palette[121] = Color.FromArgb(255, 102, 153, 255);
        palette[122] = Color.FromArgb(255, 102, 153, 204);
        palette[123] = Color.FromArgb(255, 102, 153, 153);
        palette[124] = Color.FromArgb(255, 102, 153, 102);
        palette[125] = Color.FromArgb(255, 102, 153, 51);
        palette[126] = Color.FromArgb(255, 102, 153, 0);
        palette[127] = Color.FromArgb(255, 102, 102, 255);
        palette[128] = Color.FromArgb(255, 102, 102, 204);
        palette[129] = Color.FromArgb(255, 102, 102, 153);
        palette[130] = Color.FromArgb(255, 102, 102, 102);
        palette[131] = Color.FromArgb(255, 102, 102, 51);
        palette[132] = Color.FromArgb(255, 102, 102, 0);
        palette[133] = Color.FromArgb(255, 102, 51, 255);
        palette[134] = Color.FromArgb(255, 102, 51, 204);
        palette[135] = Color.FromArgb(255, 102, 51, 153);
        palette[136] = Color.FromArgb(255, 102, 51, 102);
        palette[137] = Color.FromArgb(255, 102, 51, 51);
        palette[138] = Color.FromArgb(255, 102, 51, 0);
        palette[139] = Color.FromArgb(255, 102, 0, 255);
        palette[140] = Color.FromArgb(255, 102, 0, 204);
        palette[141] = Color.FromArgb(255, 102, 0, 153);
        palette[142] = Color.FromArgb(255, 102, 0, 102);
        palette[143] = Color.FromArgb(255, 102, 0, 51);
        palette[144] = Color.FromArgb(255, 102, 0, 0);
        palette[145] = Color.FromArgb(255, 51, 255, 255);
        palette[146] = Color.FromArgb(255, 51, 255, 204);
        palette[147] = Color.FromArgb(255, 51, 255, 153);
        palette[148] = Color.FromArgb(255, 51, 255, 102);
        palette[149] = Color.FromArgb(255, 51, 255, 51);
        palette[150] = Color.FromArgb(255, 51, 255, 0);
        palette[151] = Color.FromArgb(255, 51, 204, 255);
        palette[152] = Color.FromArgb(255, 51, 204, 204);
        palette[153] = Color.FromArgb(255, 51, 204, 153);
        palette[154] = Color.FromArgb(255, 51, 204, 102);
        palette[155] = Color.FromArgb(255, 51, 204, 51);
        palette[156] = Color.FromArgb(255, 51, 204, 0);
        palette[157] = Color.FromArgb(255, 51, 153, 255);
        palette[158] = Color.FromArgb(255,


51, 153, 204);
        palette[159] = Color.FromArgb(255, 51, 153, 153);
        palette[160] = Color.FromArgb(255, 51, 153, 102);
        palette[161] = Color.FromArgb(255, 51, 153, 51);
        palette[162] = Color.FromArgb(255, 51, 153, 0);
        palette[163] = Color.FromArgb(255, 51, 102, 255);
        palette[164] = Color.FromArgb(255, 51, 102, 204);
        palette[165] = Color.FromArgb(255, 51, 102, 153);
        palette[166] = Color.FromArgb(255, 51, 102, 102);
        palette[167] = Color.FromArgb(255, 51, 102, 51);
        palette[168] = Color.FromArgb(255, 51, 102, 0);
        palette[169] = Color.FromArgb(255, 51, 51, 255);
        palette[170] = Color.FromArgb(255, 51, 51, 204);
        palette[171] = Color.FromArgb(255, 51, 51, 153);
        palette[172] = Color.FromArgb(255, 51, 51, 102);
        palette[173] = Color.FromArgb(255, 51, 51, 51);
        palette[174] = Color.FromArgb(255, 51, 51, 0);
        palette[175] = Color.FromArgb(255, 51, 0, 255);
        palette[176] = Color.FromArgb(255, 51, 0, 204);
        palette[177] = Color.FromArgb(255, 51, 0, 153);
        palette[178] = Color.FromArgb(255, 51, 0, 102);
        palette[179] = Color.FromArgb(255, 51, 0, 51);
        palette[180] = Color.FromArgb(255, 51, 0, 0);
        palette[181] = Color.FromArgb(255, 0, 255, 255);
        palette[182] = Color.FromArgb(255, 0, 255, 204);
        palette[183] = Color.FromArgb(255, 0, 255, 153);
        palette[184] = Color.FromArgb(255, 0, 255, 102);
        palette[185] = Color.FromArgb(255, 0, 255, 51);
        palette[186] = Color.FromArgb(255, 0, 255, 0);
        palette[187] = Color.FromArgb(255, 0, 204, 255);
        palette[188] = Color.FromArgb(255, 0, 204, 204);
        palette[189] = Color.FromArgb(255, 0, 204, 153);
        palette[190] = Color.FromArgb(255, 0, 204, 102);
        palette[191] = Color.FromArgb(255, 0, 204, 51);
        palette[192] = Color.FromArgb(255, 0, 204, 0);
        palette[193] = Color.FromArgb(255, 0, 153, 255);
        palette[194] = Color.FromArgb(255, 0, 153, 204);
        palette[195] = Color.FromArgb(255, 0, 153, 153);
        palette[196] = Color.FromArgb(255, 0, 153, 102);
        palette[197] = Color.FromArgb(255, 0, 153, 51);
        palette[198] = Color.FromArgb(255, 0, 153, 0);
        palette[199] = Color.FromArgb(255, 0, 102, 255);
        palette[200] = Color.FromArgb(255, 0, 102, 204);
        palette[201] = Color.FromArgb(255, 0, 102, 153);
        palette[202] = Color.FromArgb(255, 0, 102, 102);
        palette[203] = Color.FromArgb(255, 0, 102, 51);
        palette[204] = Color.FromArgb(255, 0, 102, 0);
        palette[205] = Color.FromArgb(255, 0, 51, 255);
        palette[206] = Color.FromArgb(255, 0, 51, 204);
        palette[207] = Color.FromArgb(255, 0, 51, 153);
        palette[208] = Color.FromArgb(255, 0, 51, 102);
        palette[209] = Color.FromArgb(255, 0, 51, 51);
        palette[210] = Color.FromArgb(255, 0, 51, 0);
        palette[211] = Color.FromArgb(255, 0, 0, 255);
        palette[212] = Color.FromArgb(255, 0, 0, 204);
        palette[213] = Color.FromArgb(255, 0, 0, 153);
        palette[214] = Color.FromArgb(255, 0, 0, 102);
        palette[215] = Color.FromArgb(255, 0, 0, 51);
        palette[216] = Color.FromArgb(255, 0, 0, 0);
        palette[217] = Color.FromArgb(255, 0, 0, 0);
        palette[218] = Color.FromArgb(255, 0, 0, 0);
        palette[219] = Color.FromArgb(255, 0, 0, 0);
        palette[220] = Color.FromArgb(255, 0, 0, 0);
        palette[221] = Color.FromArgb(255, 0, 0, 0);
        palette[222] = Color.FromArgb(255, 0, 0, 0);
        palette[223] = Color.FromArgb(255, 0, 0, 0);
        palette[224] = Color.FromArgb(255, 0, 0, 0);
        palette[225] = Color.FromArgb(255, 0, 0, 0);
        palette[226] = Color.FromArgb(255, 0, 0, 0);
        palette[227] = Color.FromArgb(255, 0, 0, 0);
        palette[228] = Color.FromArgb(255, 0, 0, 0);
        palette[229] = Color.FromArgb(255, 0, 0, 0);
        palette[230] = Color.FromArgb(255, 0, 0, 0);
        palette[231] = Color.FromArgb(255, 0, 0, 0);
        palette[232] = Color.FromArgb(255, 0, 0, 0);
        palette[233] = Color.FromArgb(255, 0, 0, 0);
        palette[234] = Color.FromArgb(255, 0, 0, 0);
        palette[235] = Color.FromArgb(255, 0, 0, 0);
        palette[236] = Color.FromArgb(255, 0, 0, 0);
        palette[237] = Color.FromArgb(255, 0, 0, 0);
        palette[238] = Color.FromArgb(255, 0, 0, 0);
        palette[239] = Color.FromArgb(255, 0, 0, 0);
        palette[240] = Color.FromArgb(255, 0, 0, 0);
        palette[241] = Color.FromArgb(255, 0, 0, 0);
        palette[242] = Color.FromArgb(255, 0, 0, 0);
        palette[243] = Color.FromArgb(255, 0, 0, 0);
        palette[244] = Color.FromArgb(255, 0, 0, 0);
        palette[245] = Color.FromArgb(255, 0, 0, 0);
        palette[246] = Color.FromArgb(255, 0, 0, 0);
        palette[247] = Color.FromArgb(255, 0, 0, 0);
        palette[248] = Color.FromArgb(255, 0, 0, 0);
        palette[249] = Color.FromArgb(255, 0, 0, 0);
        palette[250] = Color.FromArgb(255, 0, 0, 0);
        palette[251] = Color.FromArgb(255, 0, 0, 0);
        palette[252] = Color.FromArgb(255, 0, 0, 0);
        palette[253] = Color.FromArgb(255, 0, 0, 0);
        palette[254] = Color.FromArgb(255, 0, 0, 0);
        palette[255] = Color.FromArgb(255, 0, 0, 0);
    }
}