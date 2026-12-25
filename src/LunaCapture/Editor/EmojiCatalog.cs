namespace LunaCapture.Editor;

// 기존 스티커는 0~6, Noto PNG는 유니코드 코드 포인트를 저장한다.
// 목록 순서나 분류를 바꿔도 기존 기록과 클립보드의 그림은 바뀌지 않는다.
internal static class EmojiCatalog
{
    internal sealed record Category(string Ko, string En, StickerKind[] Items)
    {
        public string Name => T(Ko, En);
    }

    static readonly Dictionary<StickerKind, (string Ko, string En)> Names = new();

    static Category Group(string ko, string en, (int Code, string Ko, string En)[] items)
    {
        foreach (var item in items) Names.Add((StickerKind)item.Code, (item.Ko, item.En));
        return new(ko, en, Array.ConvertAll(items, item => (StickerKind)item.Code));
    }

    public static readonly Category[] Categories =
    [
        new("최근 사용", "Recent", []),
        Group("표정", "Faces", [
            (0x1f600, "활짝", "Grinning face"), (0x1f603, "신나요", "Smiling face with open mouth"), (0x1f604, "웃음", "Smiling face with open mouth and smiling eyes"), (0x1f601, "활짝웃음", "Grinning face with smiling eyes"),
            (0x1f606, "깔깔", "Smiling face with open mouth and tightly-closed eyes"), (0x1f605, "식은땀", "Smiling face with open mouth and cold sweat"), (0x1f923, "데굴데굴", "Rolling on the floor laughing"), (0x1f602, "웃픈얼굴", "Face with tears of joy"),
            (0x1f642, "미소", "Slightly smiling face"), (0x1f643, "거꾸로", "Upside-down face"), (0x1fae0, "녹는얼굴", "Melting face"), (0x1f609, "윙크", "Winking face"),
            (0x1f60a, "수줍음", "Smiling face with smiling eyes"), (0x1f607, "천사", "Smiling face with halo"), (0x1f970, "사랑스러워", "Smiling face with smiling eyes and three hearts"), (0x1f60d, "반했어요", "Smiling face with heart-shaped eyes"),
            (0x1f929, "눈이반짝", "Grinning face with star eyes"), (0x1f618, "쪽", "Face throwing a kiss"), (0x1f617, "뽀뽀", "Kissing face"), (0x263a, "행복", "Smiling face"),
            (0x1f61a, "눈감고뽀뽀", "Kissing face with closed eyes"), (0x1f619, "입맞춤", "Kissing face with smiling eyes"), (0x1f972, "웃으며눈물", "Smiling face with tear"), (0x1f60b, "맛있다", "Face savouring delicious food"),
            (0x1f61b, "메롱", "Face with stuck-out tongue"), (0x1f61c, "윙크메롱", "Face with stuck-out tongue and winking eye"), (0x1f92a, "장난", "Grinning face with one large and one small eye"), (0x1f61d, "놀리기", "Face with stuck-out tongue and tightly-closed eyes"),
            (0x1f911, "돈눈", "Money-mouth face"), (0x1f917, "포옹", "Hugging face"), (0x1f92d, "웃음참기", "Smiling face with smiling eyes and hand covering mouth"), (0x1fae2, "놀람", "Face with open eyes and hand over mouth"),
            (0x1fae3, "빼꼼", "Face with peeking eye"), (0x1f92b, "쉿", "Face with finger covering closed lips"), (0x1f914, "고민", "Thinking face"), (0x1fae1, "경례", "Saluting face"),
            (0x1f910, "입꾹", "Zipper-mouth face"), (0x1f928, "의심", "Face with one eyebrow raised"), (0x1f610, "무표정", "Neutral face"), (0x1f611, "할말없음", "Expressionless face"),
            (0x1f636, "침묵", "Face without mouth"), (0x1fae5, "점선얼굴", "Dotted line face"), (0x1f60f, "씨익", "Smirking face"), (0x1f612, "심드렁", "Unamused face"),
            (0x1f644, "눈굴리기", "Face with rolling eyes"), (0x1f62c, "어색", "Grimacing face"), (0x1f62e, "감탄", "Face with open mouth"), (0x1f925, "거짓말", "Lying face"),
            (0x1fae8, "흔들림", "Shaking face"), (0x1f60c, "안도", "Relieved face"), (0x1f614, "시무룩", "Pensive face"), (0x1f62a, "졸림", "Sleepy face"),
            (0x1f924, "군침", "Drooling face"), (0x1f634, "쿨쿨", "Sleeping face"), (0x1f637, "마스크", "Face with medical mask"), (0x1f912, "열나요", "Face with thermometer"),
            (0x1f915, "부상", "Face with head-bandage"), (0x1f922, "울렁", "Nauseated face"), (0x1f92e, "구토", "Face with open mouth vomiting"), (0x1f927, "재채기", "Sneezing face"),
            (0x1f975, "더워", "Overheated face"), (0x1f976, "추워", "Freezing face"), (0x1f974, "헤롱", "Face with uneven eyes and wavy mouth"), (0x1f635, "어지러워", "Dizzy face"),
            (0x1f92f, "충격", "Shocked face with exploding head"), (0x1f920, "카우보이", "Face with cowboy hat"), (0x1f973, "파티", "Face with party horn and party hat"), (0x1f978, "변장", "Disguised face"),
            (0x1f60e, "멋져", "Smiling face with sunglasses"), (0x1f913, "공부", "Nerd face"), (0x1f9d0, "관찰", "Face with monocle"), (0x1f615, "혼란", "Confused face"),
            (0x1fae4, "갸웃", "Face with diagonal mouth"), (0x1f61f, "걱정", "Worried face"), (0x1f641, "속상", "Slightly frowning face"), (0x2639, "슬픔", "Frowning face"),
            (0x1f62f, "놀랐어요", "Hushed face"), (0x1f632, "깜짝", "Astonished face"), (0x1f633, "당황", "Flushed face"), (0x1f97a, "부탁", "Face with pleading eyes"),
            (0x1f979, "감동", "Face holding back tears"), (0x1f626, "당혹", "Frowning face with open mouth"), (0x1f627, "괴로움", "Anguished face"), (0x1f628, "두려움", "Fearful face"),
            (0x1f630, "진땀", "Face with open mouth and cold sweat"), (0x1f625, "실망", "Disappointed but relieved face"), (0x1f622, "눈물", "Crying face"), (0x1f62d, "엉엉", "Loudly crying face"),
            (0x1f631, "비명", "Face screaming in fear"), (0x1f616, "곤란", "Confounded face"), (0x1f623, "참기", "Persevering face"), (0x1f61e, "낙담", "Disappointed face"),
            (0x1f613, "땀", "Face with cold sweat"), (0x1f629, "지침", "Weary face"), (0x1f62b, "피곤", "Tired face"), (0x1f971, "하품", "Yawning face"),
            (0x1f624, "흥", "Face with look of triumph"), (0x1f621, "화남", "Pouting face"), (0x1f620, "짜증", "Angry face"), (0x1f92c, "분노", "Serious face with symbols covering mouth"),
            (0x1f608, "악동", "Smiling face with horns"), (0x1f47f, "악마", "Imp"), (0x1f480, "해골", "Skull"), (0x1f4a9, "응가", "Pile of poo"),
            (0x1f921, "광대", "Clown face"), (0x1f47b, "유령", "Ghost"), (0x1f47d, "외계인", "Extraterrestrial alien"), (0x1f916, "로봇", "Robot face"),
        ]),
        Group("손동작", "Hands", [
            (0x1f44b, "인사", "Waving hand sign"), (0x1f91a, "손등", "Raised back of hand"), (0x1f590, "손바닥", "Raised hand with fingers splayed"), (0x270b, "정지", "Raised hand"),
            (0x1f596, "인사해요", "Raised hand with part between middle and ring fingers"), (0x1f44c, "오케이", "Ok hand sign"), (0x1f90c, "손끝모으기", "Pinched fingers"), (0x1f90f, "조금", "Pinching hand"),
            (0x270c, "브이", "Victory hand"), (0x1f91e, "행운", "Hand with index and middle fingers crossed"), (0x1faf0, "손가락하트", "Hand with index finger and thumb crossed"), (0x1f91f, "사랑해", "I love you hand sign"),
            (0x1f918, "록", "Sign of the horns"), (0x1f919, "전화해", "Call me hand"), (0x1f44d, "좋아요", "Thumbs up sign"), (0x1f44e, "싫어요", "Thumbs down sign"),
            (0x270a, "파이팅", "Raised fist"), (0x1f44a, "주먹", "Fisted hand sign"), (0x1f91b, "왼주먹", "Left-facing fist"), (0x1f91c, "오른주먹", "Right-facing fist"),
            (0x1f44f, "박수", "Clapping hands sign"), (0x1f64c, "만세", "Person raising both hands in celebration"), (0x1faf6, "손하트", "Heart hands"), (0x1f450, "두손", "Open hands sign"),
            (0x1f932, "모은손", "Palms up together"), (0x1f91d, "악수", "Handshake"), (0x1f64f, "감사", "Person with folded hands"), (0x1f4aa, "힘내", "Flexed biceps"),
            (0x270d, "쓰기", "Writing hand"), (0x1f933, "셀카", "Selfie"),
        ]),
        Group("가리키기", "Pointers", [
            (0x1f448, "왼쪽", "Left pointing backhand index"), (0x1f449, "오른쪽", "Right pointing backhand index"), (0x1f446, "위", "Up pointing backhand index"), (0x1f447, "아래", "Down pointing backhand index"),
            (0x261d, "여기", "Up pointing index"), (0x1faf5, "당신", "Index pointing at the viewer"), (0x2b05, "왼쪽화살표", "Leftwards arrow"), (0x27a1, "오른쪽화살표", "Rightwards arrow"),
            (0x2b06, "위쪽화살표", "Upwards arrow"), (0x2b07, "아래쪽화살표", "Downwards arrow"), (0x2196, "왼쪽위", "North west arrow"), (0x2197, "오른쪽위", "North east arrow"),
            (0x2198, "오른쪽아래", "South east arrow"), (0x2199, "왼쪽아래", "South west arrow"), (0x2194, "좌우", "Left right arrow"), (0x2195, "상하", "Up down arrow"),
            (0x21a9, "돌아가기", "Leftwards arrow with hook"), (0x21aa, "넘어가기", "Rightwards arrow with hook"), (0x2934, "위로", "Arrow pointing rightwards then curving upwards"), (0x2935, "아래로", "Arrow pointing rightwards then curving downwards"),
            (0x1f503, "시계방향", "Clockwise downwards and upwards open circle arrows"), (0x1f504, "새로고침", "Anticlockwise downwards and upwards open circle arrows"), (0x1f519, "뒤로", "Back with leftwards arrow above"), (0x1f51d, "맨위", "Top with upwards arrow above"),
            (0x1f51c, "곧", "Soon with rightwards arrow above"), (0x1f51a, "끝", "End with leftwards arrow above"), (0x1f51b, "켜기", "On with exclamation mark with left right arrow above"),
        ]),
        Group("강조·피드백", "Emphasis and feedback", [
            (0x2705, "확인", "Heavy check mark"), (0x274c, "오류", "Cross mark"), (0x26a0, "주의", "Warning sign"), (0x26d4, "진입금지", "No entry"),
            (0x1f6ab, "금지", "No entry sign"), (0x2753, "질문", "Question mark ornament"), (0x2757, "강조", "Heavy exclamation mark symbol"), (0x2049, "의문", "Exclamation question mark"),
            (0x203c, "중요", "Double exclamation mark"), (0x1f4af, "백점", "Hundred points symbol"), (0x1f525, "불꽃", "Fire"), (0x2728, "반짝", "Sparkles"),
            (0x2b50, "별", "Medium star"), (0x1f31f, "빛나는별", "Glowing star"), (0x1f4a1, "아이디어", "Electric light bulb"), (0x1f3af, "목표", "Direct hit"),
            (0x1f4cc, "핀", "Pushpin"), (0x1f4cd, "위치", "Round pushpin"), (0x1f50e, "돋보기", "Right-pointing magnifying glass"), (0x1f440, "주목", "Eyes"),
            (0x1f4ac, "댓글", "Speech balloon"), (0x1f4ad, "생각", "Thought balloon"), (0x1f4e2, "알림", "Public address loudspeaker"), (0x1f6a8, "경고", "Police cars revolving light"),
            (0x1f195, "신규", "Squared new"), (0x1f197, "승인", "Squared ok"), (0x1f198, "도움", "Squared sos"),
        ]),
        Group("감정·하트", "Feelings and hearts", [
            (0x2764, "하트", "Red heart"), (0x1f9e1, "주황하트", "Orange heart"), (0x1f49b, "노랑하트", "Yellow heart"), (0x1f49a, "초록하트", "Green heart"),
            (0x1f499, "파랑하트", "Blue heart"), (0x1f49c, "보라하트", "Purple heart"), (0x1f5a4, "검정하트", "Black heart"), (0x1f90d, "흰하트", "White heart"),
            (0x1f90e, "갈색하트", "Brown heart"), (0x1fa77, "분홍하트", "Pink heart"), (0x1fa75, "하늘하트", "Light blue heart"), (0x1fa76, "회색하트", "Grey heart"),
            (0x1f494, "깨진하트", "Broken heart"), (0x2763, "하트느낌표", "Heavy heart exclamation mark ornament"), (0x1f495, "두하트", "Two hearts"), (0x1f49e, "회전하트", "Revolving hearts"),
            (0x1f493, "두근두근", "Beating heart"), (0x1f497, "커지는하트", "Growing heart"), (0x1f496, "반짝하트", "Sparkling heart"), (0x1f498, "큐피드", "Heart with arrow"),
            (0x1f49d, "선물하트", "Heart with ribbon"), (0x1f48b, "입술", "Kiss mark"), (0x1f4a2, "울컥", "Anger symbol"), (0x1f4a5, "폭발", "Collision symbol"),
            (0x1f4a6, "땀방울", "Splashing sweat symbol"), (0x1f4a4, "잠", "Sleeping symbol"), (0x1f389, "축하", "Party popper"),
        ]),
        Group("기호", "Symbols", [
            (0x1f534, "빨간원", "Large red circle"), (0x1f7e0, "주황원", "Large orange circle"), (0x1f7e1, "노란원", "Large yellow circle"), (0x1f7e2, "초록원", "Large green circle"),
            (0x1f535, "파란원", "Large blue circle"), (0x1f7e3, "보라원", "Large purple circle"), (0x1f7e4, "갈색원", "Large brown circle"), (0x26ab, "검은원", "Medium black circle"),
            (0x26aa, "흰원", "Medium white circle"), (0x1f7e5, "빨간사각형", "Large red square"), (0x1f7e7, "주황사각형", "Large orange square"), (0x1f7e8, "노란사각형", "Large yellow square"),
            (0x1f7e9, "초록사각형", "Large green square"), (0x1f7e6, "파란사각형", "Large blue square"), (0x1f7ea, "보라사각형", "Large purple square"), (0x1f7eb, "갈색사각형", "Large brown square"),
            (0x2b1b, "검은사각형", "Black large square"), (0x2b1c, "흰사각형", "White large square"), (0x1f53a, "위삼각형", "Up-pointing red triangle"), (0x1f53b, "아래삼각형", "Down-pointing red triangle"),
            (0x1f536, "주황마름모", "Large orange diamond"), (0x1f537, "파랑마름모", "Large blue diamond"), (0x2795, "더하기", "Heavy plus sign"), (0x2796, "빼기", "Heavy minus sign"),
            (0x2797, "나누기", "Heavy division sign"), (0x2716, "곱하기", "Heavy multiplication x"), (0x267b, "재활용", "Universal recycling symbol"), (0x25b6, "재생", "Right-pointing triangle"),
            (0x23f8, "일시정지", "Double vertical bar"), (0x23f9, "정지", "Square for stop"), (0x23fa, "녹화", "Circle for record"), (0x23e9, "빨리감기", "Right-pointing double triangle"),
            (0x23ea, "되감기", "Left-pointing double triangle"), (0x1f507, "음소거", "Speaker with cancellation stroke"), (0x1f50a, "소리", "Speaker with three sound waves"), (0x1f514, "알림종", "Bell"),
        ]),
        Group("동물·사물", "Animals and objects", [
            (0x1f436, "강아지", "Dog face"), (0x1f431, "고양이", "Cat face"), (0x1f42d, "생쥐", "Mouse face"), (0x1f439, "햄스터", "Hamster face"),
            (0x1f430, "토끼", "Rabbit face"), (0x1f98a, "여우", "Fox face"), (0x1f43b, "곰", "Bear face"), (0x1f43c, "판다", "Panda face"),
            (0x1f428, "코알라", "Koala"), (0x1f42f, "호랑이", "Tiger face"), (0x1f981, "사자", "Lion face"), (0x1f437, "돼지", "Pig face"),
            (0x1f438, "개구리", "Frog face"), (0x1f435, "원숭이", "Monkey face"), (0x1f648, "안볼래", "See-no-evil monkey"), (0x1f649, "안들을래", "Hear-no-evil monkey"),
            (0x1f64a, "말안할래", "Speak-no-evil monkey"), (0x1f427, "펭귄", "Penguin"), (0x1f425, "병아리", "Front-facing baby chick"), (0x1f984, "유니콘", "Unicorn face"),
            (0x1f422, "거북이", "Turtle"), (0x1f41b, "버그", "Bug"), (0x1f43e, "발자국", "Paw prints"), (0x1f331, "새싹", "Seedling"),
            (0x1f338, "벚꽃", "Cherry blossom"), (0x1f308, "무지개", "Rainbow"), (0x1f319, "달", "Crescent moon"), (0x2600, "해", "Sun with rays"),
            (0x26a1, "번개", "High voltage sign"), (0x2615, "커피", "Hot beverage"), (0x1f340, "클로버", "Four leaf clover"), (0x1f381, "선물", "Wrapped present"),
            (0x1f3c6, "트로피", "Trophy"), (0x1f680, "로켓", "Rocket"), (0x23f0, "시계", "Alarm clock"), (0x1f3ae, "게임", "Video game"),
            (0x1f4bb, "컴퓨터", "Personal computer"), (0x1f4f1, "휴대폰", "Mobile phone"), (0x1f4f7, "카메라", "Camera"), (0x1f4dd, "메모", "Memo"),
            (0x1f4ce, "클립", "Paperclip"), (0x1f4c1, "폴더", "File folder"), (0x1f512, "잠금", "Lock"), (0x1f511, "열쇠", "Key"),
            (0x1f6e0, "도구", "Hammer and wrench"),
        ]),
        new("기본 스티커", "Basic stickers", Stickers.All),
    ];

    public static bool IsKnown(int id) => (uint)id < Stickers.All.Length || Names.ContainsKey((StickerKind)id);
    public static StickerKind Restore(int id) => IsKnown(id) ? (StickerKind)id : StickerKind.Check;
    public static string Name(StickerKind kind) => Names.TryGetValue(kind, out var name) ? T(name.Ko, name.En) : T("이모지", "Emoji");

    public static string License()
    {
        using var reader = new StreamReader(typeof(EmojiCatalog).Assembly.GetManifestResourceStream("NotoEmoji-LICENSE.txt")!);
        return reader.ReadToEnd().ReplaceLineEndings("\r\n");
    }
}
