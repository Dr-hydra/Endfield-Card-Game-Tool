// SPDX-License-Identifier: AGPL-3.0-only
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Endfield.CardGame.Cloud;
using static Endfield.CardGame.UiText;

namespace Endfield.CardGame.Core;

public interface ILocalPolicy : IDisposable
{
    string Name { get; }
    Move Choose(Position p, Move[] moves, CancellationToken cancel);
}

internal static class Inference
{
    public static InferenceSession Open(string path)
    {
        using var options = new SessionOptions { IntraOpNumThreads = 2, InterOpNumThreads = 1 };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        return new InferenceSession(path, options);
    }

    public static float[] Run(InferenceSession model, params NamedOnnxValue[] inputs)
    {
        using var results = model.Run(inputs);
        var scores = results.Single().AsTensor<float>().ToArray();
        if (scores.Any(x => !float.IsFinite(x))) throw new InvalidDataException(Tr("模型评分无效。", "Invalid model scores."));
        return scores;
    }

    public static NamedOnnxValue Tensor<T>(string name, T[] data, params int[] shape) =>
        NamedOnnxValue.CreateFromTensor(name, new DenseTensor<T>(data, shape));
}

// Reference policy for conversion checks and matched-deal evaluation.
public sealed class DouZeroPolicy(string folder) : ILocalPolicy
{
    private readonly Dictionary<string, InferenceSession> _models = [];
    public string Name => "DouZero-WP";

    public static string Model(Seat landlord) => landlord switch
    {
        Seat.Self => "landlord", Seat.Left => "landlord_up", _ => "landlord_down"
    };

    public static (float[] X, float[] Z) Encode(Position p, Move[] moves)
    {
        var cards = new Cards[3];
        var last = new Cards[3];
        int bombs = 0;
        foreach (var t in p.History)
        {
            cards[(int)t.Seat] += t.Cards;
            last[(int)t.Seat] = t.Cards;
            if (t.Cards.Count == 4 && t.Cards[t.Cards.Highest] == 4 ||
                t.Cards.Count == 2 && t.Cards[Cards.Small] + t.Cards[Cards.Big] == 2) bombs++;
        }

        var stride = p.Landlord == Seat.Self ? 373 : 484;
        var x = new float[stride * moves.Length];
        var z = new float[810 * moves.Length];
        int index = 0;
        void WriteCount(Seat seat, int slots)
        {
            x[index + p.Counts.Get(seat) - 1] = 1;
            index += slots;
        }
        void Write(Cards set)
        {
            WriteCards(x, index, set);
            index += 54;
        }

        Write(p.Hand);
        Write(p.Outside ?? throw new InvalidOperationException(Tr("历史不完整，无法还原模型输入。", "Cannot reconstruct the model input from partial history.")));
        if (p.Landlord == Seat.Self)
        {
            Write(p.ToBeat);
            Write(cards[(int)Seat.Right]);
            Write(cards[(int)Seat.Left]);
            WriteCount(Seat.Right, 17);
            WriteCount(Seat.Left, 17);
        }
        else
        {
            var partner = p.Landlord == Seat.Left ? Seat.Right : Seat.Left;
            Write(cards[(int)p.Landlord]);
            Write(cards[(int)partner]);
            Write(p.ToBeat);
            Write(last[(int)p.Landlord]);
            Write(last[(int)partner]);
            WriteCount(p.Landlord, 20);
            WriteCount(partner, 17);
        }
        x[index + bombs] = 1;
        for (int i = 0; i < Math.Min(15, p.History.Length); i++)
            WriteCards(z, (14 - i) * 54, p.History[^(i + 1)].Cards);
        for (int i = 0; i < moves.Length; i++)
        {
            if (i > 0)
            {
                Array.Copy(z, 0, z, i * 810, 810);
                Array.Copy(x, 0, x, i * stride, stride - 54);
            }
            WriteCards(x, (i + 1) * stride - 54, moves[i].Cards);
        }
        return (x, z);
    }

    private static void WriteCards(float[] dest, int offset, Cards set)
    {
        for (int r = 0; r < 15; ++r)
            Array.Fill(dest, 1f, offset + Math.Min(4 * r, 53), set[r]);
    }

    public Move Choose(Position p, Move[] moves, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var name = Model(p.Landlord);
        if (!_models.TryGetValue(name, out var model))
            _models[name] = model = Inference.Open(Path.Combine(folder, name + ".onnx"));
        var (x, z) = Encode(p, moves);
        var scores = Inference.Run(model, Inference.Tensor("x", x, moves.Length, x.Length / moves.Length),
            Inference.Tensor("z", z, moves.Length, 5, 162));
        cancel.ThrowIfCancellationRequested();
        return moves[Array.IndexOf(scores, scores.Max())];
    }

    public void Dispose()
    {
        foreach (var model in _models.Values) model.Dispose();
    }
}
