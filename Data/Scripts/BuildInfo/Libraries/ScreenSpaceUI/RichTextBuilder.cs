using System;
using System.Collections.Generic;
using System.Text;
using Digi.BuildInfo.Utilities;
using VRage.Collections;
using VRage.Game;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    public sealed class RichTextBuilder
    {
        StringBuilder TmpSB;
        RichText RichText;
        int DefinedCapacity;

        public readonly ListReader<string> FinishErrors;
        readonly List<string> Errors = new List<string>(0);

        /// <summary>
        /// </summary>
        /// <param name="richText">optional</param>
        /// <param name="capacity">stringbuilder capacity, use as high as you expect it to reach</param>
        public RichTextBuilder(RichText richText = null, int capacity = 256)
        {
            DefinedCapacity = capacity;
            RichText = richText;
            TmpSB = new StringBuilder(capacity);
            FinishErrors = Errors;
        }

        public RichTextBuilder Start()
        {
            TmpSB.Clear();
            return this;
        }

        public RichTextBuilder Line()
        {
            TmpSB.Append('\n');
            return this;
        }

        public RichTextBuilder CleanLine()
        {
            TmpSB.Append("</*>\n");
            return this;
        }

        public RichTextBuilder Text(string text)
        {
            TmpSB.Append(text);
            return this;
        }

        public RichTextBuilder Text(string text, int startIdx, int count)
        {
            TmpSB.Append(text, startIdx, count);
            return this;
        }

        public RichTextBuilder Text(char ch, int repeat = 1)
        {
            TmpSB.Append(ch, repeat);
            return this;
        }

        public RichTextBuilder TextEscaped(string text)
        {
            TmpSB.EnsureCapacity(TmpSB.Length + text.Length);

            for(int i = 0; i < TmpSB.Length; i++)
            {
                char c = text[i];
                if(c == RichText.OpenSymbol)
                    TmpSB.Append(RichText.OpenSymbolEscaped);
                else
                    TmpSB.Append(c);
            }

            return this;
        }

        public RichTextBuilder Number(float number, int round = 2)
        {
            TmpSB.Number(number);
            return this;
        }

        public RichTextBuilder RoundedNumber(float number, int digits)
        {
            TmpSB.RoundedNumber(number, digits);
            return this;
        }

        public RichTextBuilder Color(Color color)
        {
            TmpSB.Append("<c:").Append(color.R)
                .Append(',').Append(color.G)
                .Append(',').Append(color.B);

            if(color.A < 255)
                TmpSB.Append(',').Append(color.A);

            TmpSB.Append('>');
            return this;
        }

        public RichTextBuilder Image(MyDefinitionId defId, float? linesHigh = null, float? linesWide = null)
        {
            string typeName = defId.TypeId.ToString(); // Type.Name so hopefully no alloc
            int skip = "MyObjectBuilder_".Length;
            TmpSB.Append("<img:");
            TmpSB.Append(typeName, skip, typeName.Length - skip);
            TmpSB.Append('/');
            TmpSB.Append(defId.SubtypeName); // dictionary lookup

            if(linesHigh.HasValue)
                TmpSB.Append(':').Append(linesHigh.Value.ToString("0.######"));

            if(linesWide.HasValue)
                TmpSB.Append(':').Append(linesWide.Value.ToString("0.######"));

            TmpSB.Append('>');
            return this;
        }

        public RichTextBuilder Image(string textureId, float? linesHigh = null, float? linesWide = null)
        {
            TmpSB.Append("<img:");
            TmpSB.Append(textureId);

            if(linesHigh.HasValue)
                TmpSB.Append(':').Append(linesHigh.Value.ToString("0.######"));

            if(linesWide.HasValue)
                TmpSB.Append(':').Append(linesWide.Value.ToString("0.######"));

            TmpSB.Append('>');
            return this;
        }

        public RichTextBuilder Underline()
        {
            TmpSB.Append("<u>");
            return this;
        }

        public RichTextBuilder Scale(float scale)
        {
            TmpSB.Append("<s:").Append(scale).Append('>');
            return this;
        }

        public RichTextBuilder CloseAll()
        {
            TmpSB.Append("</*>");
            return this;
        }

        public RichTextBuilder CloseLast()
        {
            TmpSB.Append("</>");
            return this;
        }

        public RichTextBuilder TrimEndWhitespace()
        {
            int idx = TmpSB.Length - 1;

            while(true)
            {
                if(idx < 0)
                    break;

                char c = TmpSB[idx];
                if(c != ' ' && c != '\n' && c != '\r')
                    break;

                idx--;
            }

            TmpSB.Length = idx + 1;
            return this;
        }

        public bool Finish()
        {
            if(RichText == null) throw new Exception("No RichText given to feed to!");

            Errors.Clear();
            RichText.SetText(ToString(), Errors);
            return Errors.Count == 0;
        }

        public bool Finish(RichText richText)
        {
            TrimEndWhitespace();

            Errors.Clear();
            richText.SetText(ToString(), Errors);
            return Errors.Count == 0;
        }

        public override string ToString()
        {
            string text = TmpSB.ToString();

            if(TmpSB.Capacity > DefinedCapacity)
            {
                if(UiCore.IsDevMode)
                    UiCore.Error($"{GetType().Name}: capacity was exceeded! defined={DefinedCapacity} vs {TmpSB.Capacity}");

                DefinedCapacity = MathHelper.GetNearestBiggerPowerOfTwo(TmpSB.Capacity);
                TmpSB = new StringBuilder(DefinedCapacity);
                TmpSB.Append(text);
            }

            return text;
        }
    }
}
