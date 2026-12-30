package com.lunce.soundmanager;

import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.TextView;
import org.json.JSONArray;
import org.json.JSONObject;
import java.util.Arrays;
import java.util.Locale;

/** The normal state poll carries 100 ms peaks, so brief sounds between polls stay visible. */
final class MixMonitor extends View {
    private final TextView caption;
    private final float[] peaks = new float[50];
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);

    MixMonitor(LinearLayout parent) {
        super(parent.getContext());
        caption=Ui.text(parent,"",13,Ui.SUB);
        parent.addView(this,new LinearLayout.LayoutParams(-1,Ui.dp(getContext(),60)));
        clear();
    }

    void clear() {
        setVisibility(GONE);
        caption.setVisibility(GONE);
    }

    void show(JSONObject state) {
        JSONArray history=state.optJSONArray("peakHistory");
        if (history==null || history.length()==0) { clear(); return; }
        Arrays.fill(peaks,0);
        int count=Math.min(history.length(),peaks.length);
        float max=0;
        for (int i=0;i<count;i++) {
            double value=history.optDouble(history.length()-count+i,0);
            if (!Double.isFinite(value)) continue;
            float peak=(float)Math.max(0,Math.min(1,value));
            peaks[peaks.length-count+i]=peak;
            max=Math.max(max,peak);
        }
        JSONObject diagnostics=state.optJSONObject("diagnostics");
        int selected=diagnostics==null ? 0 : diagnostics.optInt("outputCount");
        String devices=selected>0 ? "  ·  장치 "+diagnostics.optInt("readyOutputCount")+"/"+selected+"개 준비" : "";
        String level=max==0 ? "무음" : String.format(Locale.KOREA,"%.1f dBFS",20*Math.log10(max));
        caption.setText("최근 5초 피크  "+level+devices);
        caption.setVisibility(VISIBLE);
        setVisibility(VISIBLE);
        invalidate();
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        float step=getWidth()/(float)peaks.length;
        paint.setColor(Ui.SUB);
        paint.setAlpha(70);
        for (int i=0;i<=2;i++) {
            float y=(getHeight()-1)*i/2f;
            canvas.drawLine(0,y,getWidth(),y,paint);
        }
        paint.setColor(Ui.ACCENT);
        for (int i=0;i<peaks.length;i++) {
            float scale=(float)(1+Math.log10(Math.max(.001,peaks[i]))/3);
            canvas.drawRect(i*step,getHeight()*(1-scale),(i+.78f)*step,getHeight(),paint);
        }
    }
}
