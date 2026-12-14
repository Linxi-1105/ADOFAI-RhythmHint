using System;
using System.IO;

namespace RhythmHint.Core;

/// <summary>核岭回归。一次加载嵌入的均值、标准差、标准化中心和权重。生成过程见 tools/difficulty-kernel.py。</summary>
internal sealed class DifficultyKernel
{
    private const int Width = 38;
    private readonly double offset;
    private readonly double[] mean, scale, centers, weights;

    public DifficultyKernel(Stream model)
    {
        using var reader = new BinaryReader(model, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != 0x314b4852 || reader.ReadInt32() != Width)
            throw new InvalidDataException("难度模型版本或特征维数不匹配");
        int count = reader.ReadInt32();
        if (count < 1 || count > 100000) throw new InvalidDataException("模型行数异常");
        offset = Read(reader);
        mean = Vector(reader, Width);
        scale = Vector(reader, Width);
        foreach (double s in scale) if (!(s > 0)) throw new InvalidDataException("标准差须大于零");
        centers = Vector(reader, Width * count);
        weights = Vector(reader, count);
        if (model.ReadByte() != -1) throw new InvalidDataException("模型包含多余数据");
    }

    private static double Read(BinaryReader reader)
    {
        double v = reader.ReadDouble();
        if (double.IsNaN(v) || double.IsInfinity(v)) throw new InvalidDataException("模型数值异常");
        return v;
    }

    private static double[] Vector(BinaryReader reader, int count)
    {
        var data = new double[count];
        for (int i = 0; i < count; i++) data[i] = Read(reader);
        return data;
    }

    public double Score(double[] features)
    {
        if (features.Length != Width) throw new ArgumentException("特征维数不匹配");
        var z = new double[Width];
        for (int i = 0; i < Width; i++)
        {
            if (double.IsNaN(features[i]) || double.IsInfinity(features[i]))
                throw new ArgumentException("特征数值异常");
            z[i] = Math.Max(-5, Math.Min(5, (features[i] - mean[i]) / scale[i]));
        }
        // 同时考虑与校准谱的距离和全局线性趋势。
        double score = offset;
        for (int row = 0, n = 0; row < weights.Length; row++)
        {
            double square = 0, dot = 0;
            for (int i = 0; i < Width; i++)
            {
                double x = centers[n++], d = x - z[i];
                square += d * d;
                dot += x * z[i];
            }
            double r = Math.Sqrt(square / Width);
            score += weights[row] * ((1 + r) * Math.Exp(-r) + dot / Width + 1);
        }
        if (double.IsNaN(score) || double.IsInfinity(score)) throw new ArithmeticException("模型输出异常");
        return score;
    }
}
