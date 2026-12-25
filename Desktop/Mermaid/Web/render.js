// 같은 뷰에서 한 번에 하나의 요청만 처리한다. 본문 기준 너비의 두 배로 캡처한다.
window.startDiagram = async (source, dark) => {
    window.diagramResult = null;
    const chart = document.getElementById("chart");
    chart.replaceChildren();
    document.documentElement.style.background = dark ? "#0d1117" : "#ffffff";
    try {
        mermaid.initialize({
            startOnLoad: false, securityLevel: "strict", suppressErrorRendering: true,
            secure: ["secure", "securityLevel", "startOnLoad", "maxTextSize", "maxEdges", "suppressErrorRendering"],
            theme: dark ? "dark" : "default", flowchart: { diagramPadding: 48 },
            gantt: { useWidth: 1200 }, pie: { useWidth: 1200 }, sequence: { diagramMarginY: 40 }
        });
        const { svg } = await mermaid.render("diagram", source);
        chart.innerHTML = svg;
        await document.fonts.ready;
        const height = Math.ceil(chart.querySelector("svg").getBoundingClientRect().height);
        if (!(height > 0 && height <= 8192)) throw Error("도표가 너무 크거나 표시할 내용이 없습니다.");
        document.body.style.height = height + "px";
        window.diagramResult = JSON.stringify({height});
    } catch (e) {
        chart.replaceChildren();
        window.diagramResult = JSON.stringify({error: String(e.message || e).slice(0, 600)});
    }
};
