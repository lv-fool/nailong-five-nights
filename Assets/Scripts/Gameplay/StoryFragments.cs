namespace NailongFNAF.Gameplay
{
    /// <summary>
    /// 可选阅读的生活残片。不是结局判定，也不记录阅读次数。
    /// 这些是第一版叙事草稿：不直接给角色贴心理标签。
    /// </summary>
    public static class StoryFragments
    {
        private static readonly string[] Nights =
        {
            "校门口的车一辆辆开走。他把书包搁在脚边，跟门卫说再等一会儿。",
            "雨下起来前他说不用接。走到街口，还是站在屋檐下回头看了一眼。",
            "出门时他嫌那句叮嘱太长。夜里热饭，听着微波炉响，却想不起最后半句。",
            "报平安的消息打了又改。发出去之前，他把房租和加班那两行删了。",
            "旧书包、凉透的饭、删掉的消息。换了好几间出租屋，搬家时一样都没落下。"
        };

        private static readonly string[] PhoneLines =
        {
            "小时候等人来接，大人总夸他乖。其实只是没人问过他，天黑了怕不怕。",
            "「大了就得自己走」——大人都这么说。可那天雨那么大，伞明明就在门边。",
            "有人笑他离不开家，也有人嫌他不爱打电话。明明是一张嘴，怎么说都是他的错。",
            "报喜不报忧，听着是挺懂事的。可那些不太好的事，他到底能说给谁听呢。",
            "「过去的事就别提了」——这话我也说过。可你每次搬家，怎么一样都没舍得扔。"
        };

        public static string Night(int night)
        {
            return night >= 0 && night < Nights.Length ? Nights[night] : string.Empty;
        }

        public static NaibaoCallLine Phone(int night)
        {
            return new NaibaoCallLine
            {
                Text = night >= 0 && night < PhoneLines.Length ? PhoneLines[night] : string.Empty,
                Pose = NaibaoPose.Bored,
                Id = string.Empty
            };
        }
    }
}
