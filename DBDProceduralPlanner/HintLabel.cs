using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

using LightWinUI3;







namespace DBDProceduralPlanner
{
    /* How the hint text stands out: plain, in the accent color, or in the caution or critical color. */
    public enum HintSeverity
    {
        Normal,
        Accent,
        Caution,
        Critical
    }





    /* Small grey text under a field, wraps to the width it gets and grows to fit. */
    public class HintLabel : LightLabel
    {
        private HintSeverity severity = HintSeverity.Normal;


        public HintLabel()
        {
            this.AutoSize = false;
            this.TextStyle = TextStyle.Caption;
            this.TextLevel = TextLevel.Secondary;
            Theme.Changed += Theme_Changed;
        }


        [Category("Appearance")]
        [Description("Draws the text in the accent color instead of the secondary text color.")]
        [DefaultValue(false)]
        public bool IsHighlighted
        {
            get { return this.severity == HintSeverity.Accent; }
            set { this.Severity = value ? HintSeverity.Accent : HintSeverity.Normal; }
        }


        [Category("Appearance")]
        [Description("Normal, Accent, Caution or Critical; the last two use the theme's caution or critical color.")]
        [DefaultValue(HintSeverity.Normal)]
        public HintSeverity Severity
        {
            get { return this.severity; }
            set
            {
                if (this.severity == value)
                    return;

                this.severity = value;
                this.ApplySeverity();
            }
        }


        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Theme.Changed -= Theme_Changed;

            base.Dispose(disposing);
        }


        private void Theme_Changed(object sender, EventArgs e)
        {
            if (this.severity == HintSeverity.Caution || this.severity == HintSeverity.Critical)
                this.ApplySeverity();
        }


        private void ApplySeverity()
        {
            this.TextLevel = this.severity == HintSeverity.Accent ? TextLevel.Accent : TextLevel.Secondary;

            if (this.severity == HintSeverity.Caution)
                this.Colors.Text.Default = Theme.Palette.Caution;
            else if (this.severity == HintSeverity.Critical)
                this.Colors.Text.Default = Theme.Palette.Critical;
            else
                this.Colors.Text.Default = Color.Empty;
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
