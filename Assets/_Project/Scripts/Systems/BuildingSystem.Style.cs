using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 건축 재료 고르기. 어떤 재료로 지을지 정하는 규칙은 전부 여기 있다.
    /// 고르는 방식을 바꾸려면(가진 재료만 보이기, 근처 재료로 자동 선택 등) StyleFor만 고치면 된다.
    /// 재료의 종류, 값, 이름은 BuildPieceCatalog가 정한다.
    /// </summary>
    public partial class BuildingSystem
    {
        /// <summary>지금 고른 부품을 지을 재료.</summary>
        public BuildPieceStyle SelectedStyle => selectedStyle;

        /// <summary>
        /// 부품을 골랐을 때 쓸 재료. 직접 고른 적이 있으면 그 재료를 지키고, 없으면 가진 재료로 바로 지을 수 있는
        /// 첫 재료를 쓴다. 귀한 석재, 강철, 대리석은 저절로 고르지 않는다. 지을 수 있는 것이 없으면 Basic이다.
        /// </summary>
        public BuildPieceStyle StyleFor(BuildPieceType type)
        {
            if (chosenStyles.TryGetValue(type, out BuildPieceStyle chosen))
                return chosen;

            IReadOnlyList<BuildPieceStyle> styles = BuildPieceCatalog.GetStyles(type);
            for (int i = 0; i < styles.Count; i++)
            {
                if (BuildPieceCatalog.GetStartTier(styles[i]) == 1 && HasMaterialsFor(type, styles[i]))
                    return styles[i];
            }
            return BuildPieceStyle.Basic;
        }

        /// <summary>지금 부품의 재료를 직접 고른다. 부품마다 따로 기억한다. 그 부품에 없는 재료면 무시한다.</summary>
        public void SelectStyle(BuildPieceStyle style)
        {
            if (placementMode != BuildPlacementMode.Piece || BuildPieceCatalog.ClampStyle(selectedType, (int)style) != style)
                return;

            chosenStyles[selectedType] = style;
            if (selectedStyle == style)
                return;

            selectedStyle = style;
            Changed?.Invoke();
        }

        /// <summary>목록의 다음 재료로 넘긴다. 끝에서는 처음으로 돌아간다.</summary>
        public void CycleStyle()
        {
            IReadOnlyList<BuildPieceStyle> styles = BuildPieceCatalog.GetStyles(selectedType);
            for (int i = 0; i < styles.Count; i++)
            {
                if (styles[i] == selectedStyle)
                {
                    SelectStyle(styles[(i + 1) % styles.Count]);
                    return;
                }
            }
        }
    }
}
