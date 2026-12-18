using System;
using System.Collections.Generic;
using System.Text;
using Digi.BuildInfo.Utilities;
using VRage.Collections;
using VRage.Game;
using VRage.ObjectBuilders;
using VRageMath;

namespace Digi.ScreenSpaceUI
{
    public sealed class RichTextBuilder : IDisposable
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

        /// <summary>Clears the buffer for re-use.</summary>
        public RichTextBuilder Start()
        {
            TmpSB.Clear();
            return this;
        }

        /// <summary>New line</summary>
        public RichTextBuilder Line()
        {
            TmpSB.Append('\n');
            return this;
        }

        /// <summary>New line + reset formatting</summary>
        public RichTextBuilder CleanLine()
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.CloseAll)
                .Append(RichText.CloseSymbol)
                .Append('\n');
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

        public RichTextBuilder DefId(MyDefinitionId id)
        {
            string typeName = id.TypeId.ToString();
            int index = typeName.IndexOf('_') + 1;

            if(index > -1)
                TmpSB.Append(typeName, index, typeName.Length - index);
            else
                TmpSB.Append(typeName);

            TmpSB.Append("/").Append(id.SubtypeName);
            return this;
        }

        public RichTextBuilder DefId(SerializableDefinitionId id)
        {
            string typeName = id.TypeId.ToString();
            int index = typeName.IndexOf('_') + 1;

            if(index > -1)
                TmpSB.Append(typeName, index, typeName.Length - index);
            else
                TmpSB.Append(typeName);

            TmpSB.Append("/").Append(id.SubtypeName);
            return this;
        }

        public RichTextBuilder TextEscaped(string text)
        {
            int addedLength = 0;

            for(int i = 0; i < text.Length; i++)
            {
                if(text[i] == RichText.OpenSymbol)
                    addedLength++;
            }

            if(addedLength == 0)
            {
                TmpSB.Append(text);
                return this;
            }

            TmpSB.EnsureCapacity(TmpSB.Length + text.Length + addedLength);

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

        public RichTextBuilder TextEscaped(StringBuilder text)
        {
            int addedLength = 0;

            for(int i = 0; i < text.Length; i++)
            {
                if(text[i] == RichText.OpenSymbol)
                    addedLength++;
            }

            if(addedLength == 0)
            {
                TmpSB.AppendStringBuilder(text);
                return this;
            }

            TmpSB.EnsureCapacity(TmpSB.Length + text.Length + addedLength);

            for(int i = 0; i < text.Length; i++)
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
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Color).Append(RichText.ValueSymbol)
                .Append(color.R).Append(RichText.ArgSymbol)
                .Append(color.G).Append(RichText.ArgSymbol)
                .Append(color.B);

            if(color.A < 255)
                TmpSB.Append(RichText.ArgSymbol).Append(color.A);

            TmpSB.Append(RichText.CloseSymbol);
            return this;
        }

        public RichTextBuilder Color(string hex)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Color).Append(RichText.ValueSymbol)
                .Append(hex).Append(RichText.CloseSymbol);
            return this;
        }

        public RichTextBuilder Font(string font)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Font).Append(RichText.ValueSymbol)
                .Append(font).Append(RichText.CloseSymbol);
            return this;
        }

        /// <summary>
        /// Starts a link format with the given ID.
        /// </summary>
        /// <param name="linkId">Link ID for the click event to receive.</param>
        /// <param name="text">Optional, if provided it will append the text and <see cref="CloseLast()"/>.</param>
        /// <returns>the builder to continue</returns>
        public RichTextBuilder Link(string linkId, string text = null)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Link).Append(RichText.ValueSymbol).Append(linkId).Append(RichText.CloseSymbol);
            if(text != null)
            {
                TmpSB.Append(text);
                TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.CloseLast).Append(RichText.CloseSymbol);
            }
            return this;
        }

        public RichTextBuilder Image(MyDefinitionId defId, float? linesHigh = null, float? linesWide = null)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Image).Append(RichText.ValueSymbol);

            string typeName = defId.TypeId.ToString(); // Type.Name so hopefully no alloc
            const int skip = 16; // skip the "MyObjectBuilder_" prefix
            TmpSB.Append(typeName, skip, typeName.Length - skip).Append('/').Append(defId.SubtypeName);

            if(linesHigh.HasValue)
                TmpSB.Append(RichText.ArgSymbol).Append(linesHigh.Value.ToString("0.######"));

            if(linesWide.HasValue)
                TmpSB.Append(RichText.ArgSymbol).Append(linesWide.Value.ToString("0.######"));

            TmpSB.Append(RichText.CloseSymbol);
            return this;
        }

        public RichTextBuilder Image(string textureId, float? linesHigh = null, float? linesWide = null)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Image).Append(RichText.ValueSymbol)
                .Append(textureId);

            if(linesHigh.HasValue)
                TmpSB.Append(RichText.ArgSymbol).Append(linesHigh.Value.ToString("0.######"));

            if(linesWide.HasValue)
                TmpSB.Append(RichText.ArgSymbol).Append(linesWide.Value.ToString("0.######"));

            TmpSB.Append(RichText.CloseSymbol);
            return this;
        }

        /// <summary>Starts underline formatting.</summary>
        /// <param name="text">If provided, appends the text and calls <see cref="CloseLast()"/></param>
        /// <returns>the builder to continue</returns>
        public RichTextBuilder Underline(string text = null)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Underline).Append(RichText.CloseSymbol);
            if(text != null)
            {
                TmpSB.Append(text);
                TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.CloseLast).Append(RichText.CloseSymbol);
            }
            return this;
        }

        public RichTextBuilder Scale(float scale)
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.Scale).Append(RichText.ValueSymbol)
                .Append(scale).Append(RichText.CloseSymbol);
            return this;
        }

        public RichTextBuilder CloseAll()
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.CloseAll)
                .Append(RichText.CloseSymbol);
            return this;
        }

        public RichTextBuilder CloseLast()
        {
            TmpSB.Append(RichText.OpenSymbol).Append(RichText.Tag.CloseLast)
                .Append(RichText.CloseSymbol);
            return this;
        }

        public RichTextBuilder TrimEndWhitespace()
        {
            int idx = TmpSB.Length - 1;

            while(idx >= 0)
            {
                char c = TmpSB[idx];
                if(c != ' '
                 & c != '\n'
                 & c != '\r'
                 & c != '\t')
                    break;

                idx--;
            }

            TmpSB.Length = idx + 1;
            return this;
        }

        /// <summary>Finishes the build (<see cref="ToString"/>) and sets the text to the given RichText in the constructor.</summary>
        /// <returns>false if there were any parsing errors (text is set either way)</returns>
        /// <exception cref="ArgumentNullException">If the builder was created without a RichText reference.</exception>
        public bool Finish()
        {
            if(RichText == null)
                throw new ArgumentNullException("No RichText given to feed to!");

            Errors.Clear();
            RichText.SetText(ToString(), Errors);
            return Errors.Count == 0;
        }

        /// <summary>Finishes the build (<see cref="ToString"/>) and sets the text to the supplied RichText object (ignores the one in the constructor if one was given).</summary>
        /// <param name="richText">The RichText to SetText() upon</param>
        /// <returns>false if there were any parsing errors (text is set either way)</returns>
        public bool Finish(RichText richText)
        {
            Errors.Clear();
            richText.SetText(ToString(), Errors);
            return Errors.Count == 0;
        }

        /// <summary>For the using() pattern.</summary>
        /// <exception cref="ArgumentNullException">If the builder was created without a RichText reference.</exception>
        void IDisposable.Dispose() // for the using() pattern
        {
            if(RichText == null)
                throw new ArgumentNullException("No RichText given to pass to!");

            Errors.Clear();
            RichText.SetText(ToString(), Errors);
        }

        /// <summary>Finishes the build and returns it as a string</summary>
        public override string ToString()
        {
            TrimEndWhitespace();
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
