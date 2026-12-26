namespace ComputerAPI
{
    /// <summary>
    /// Standard IMA ADPCM 4-bit codec (4:1 compression for 16-bit mono PCM voice frames).
    /// </summary>
    public static class AdpcmCodec
    {
        public sealed class State
        {
            public short Predictor;
            public int Index;

            public void Reset()
            {
                Predictor = 0;
                Index = 0;
            }
        }

        private static readonly int[] IndexTable = new int[]
        {
            -1, -1, -1, -1, 2, 4, 6, 8,
            -1, -1, -1, -1, 2, 4, 6, 8
        };

        private static readonly int[] StepTable = new int[]
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17,
            19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
            50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
            130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
            337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
            876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
            2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
            5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        public static void Encode(short[] samples, int count, byte[] output, int offset, State state)
        {
            int predictor = state.Predictor;
            int index = state.Index;

            for (int i = 0; i < count; i++)
            {
                int step = StepTable[index];
                int diff = samples[i] - predictor;
                int nibble = 0;
                if (diff < 0)
                {
                    nibble = 8;
                    diff = -diff;
                }

                int vpdiff = step >> 3;
                if (diff >= step) { nibble |= 4; diff -= step; vpdiff += step; }
                step >>= 1;
                if (diff >= step) { nibble |= 2; diff -= step; vpdiff += step; }
                step >>= 1;
                if (diff >= step) { nibble |= 1; vpdiff += step; }

                predictor += (nibble & 8) != 0 ? -vpdiff : vpdiff;
                if (predictor > 32767) predictor = 32767;
                else if (predictor < -32768) predictor = -32768;

                index += IndexTable[nibble];
                if (index < 0) index = 0;
                else if (index > 88) index = 88;

                if ((i & 1) == 0) output[offset + (i >> 1)] = (byte)nibble;
                else output[offset + (i >> 1)] |= (byte)(nibble << 4);
            }

            state.Predictor = (short)predictor;
            state.Index = index;
        }

        public static int Decode(byte[] input, int offset, int byteCount, short[] output, State state)
        {
            int predictor = state.Predictor;
            int index = state.Index;
            int outPos = 0;

            for (int i = 0; i < byteCount; i++)
            {
                byte b = input[offset + i];
                for (int j = 0; j < 2; j++)
                {
                    int nibble = j == 0 ? (b & 0x0F) : (b >> 4);
                    int step = StepTable[index];
                    int vpdiff = step >> 3;
                    if ((nibble & 4) != 0) vpdiff += step;
                    if ((nibble & 2) != 0) vpdiff += step >> 1;
                    if ((nibble & 1) != 0) vpdiff += step >> 2;

                    predictor += (nibble & 8) != 0 ? -vpdiff : vpdiff;
                    if (predictor > 32767) predictor = 32767;
                    else if (predictor < -32768) predictor = -32768;

                    index += IndexTable[nibble];
                    if (index < 0) index = 0;
                    else if (index > 88) index = 88;

                    output[outPos++] = (short)predictor;
                }
            }

            state.Predictor = (short)predictor;
            state.Index = index;
            return outPos;
        }
    }
}
