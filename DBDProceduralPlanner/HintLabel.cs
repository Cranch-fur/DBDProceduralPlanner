using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

using LightWinUI3;






namespace DBDProceduralPlanner
{
    /* Small grey text under a field, wraps to the width it gets and grows to fit. */
    public class HintLabel : LightLabel
    {
        public HintLabel()
        {
            this.AutoSize = false;
            this.TextStyle = TextStyle.Caption;
            this.TextLevel = TextLevel.Secondary;
        }


        [Category("Appearance")]
        [Description("Draws the text in the accent color instead of the secondary text color.")]
        [DefaultValue(false)]
        public bool IsHighlighted
        {
            get { return this.TextLevel == TextLevel.Accent; }
            set { this.TextLevel = value ? TextLevel.Accent : TextLevel.Secondary; }
        }


        private void FitHeight()
        {
            if (this.Width <= 1)
                return;

            int height = this.GetPreferredSize(new Size(this.Width, 0)).Height;
            if (height != this.Height)
                this.Height = height;
        }


        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            this.FitHeight();
        }


        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            this.FitHeight();
        }


        protected override void OnRightToLeftChanged(EventArgs e)
        {
            base.OnRightToLeftChanged(e);
            this.TextAlign = this.RightToLeft == RightToLeft.Yes ? ContentAlignment.TopRight : ContentAlignment.TopLeft;
        }
    }
}
