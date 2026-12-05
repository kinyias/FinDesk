import type { APIRoute } from 'astro';
import knowledgeBase from '../../data/findesk-rag-knowledge.json';

export const prerender = false;

interface KnowledgeChunk {
	id: string;
	title: string;
	category: string;
	url: string;
	keywords: string[];
	content: string;
}

function normalizeVi(text: string): string {
	return text
		.toLowerCase()
		.normalize('NFD')
		.replace(/[\u0300-\u036f]/g, '')
		.replace(/đ/g, 'd')
		.replace(/[^a-z0-9\s/+.-]/g, ' ')
		.replace(/\s+/g, ' ')
		.trim();
}

function retrieveTopChunks(query: string, topK = 4): KnowledgeChunk[] {
	const normQuery = normalizeVi(query);
	const tokens = normQuery.split(' ').filter((t) => t.length >= 2);
	const chunks = knowledgeBase as KnowledgeChunk[];

	const scored = chunks.map((chunk) => {
		const normTitle = normalizeVi(chunk.title);
		const normContent = normalizeVi(chunk.content);
		const normKeywords = chunk.keywords.map(normalizeVi);

		let score = 0;
		for (const kw of normKeywords) {
			if (normQuery.includes(kw)) score += 6;
		}
		for (const tok of tokens) {
			if (normTitle.includes(tok)) score += 3;
			if (normKeywords.some((k) => k.includes(tok))) score += 2.5;
			if (normContent.includes(tok)) score += 1;
		}
		return { chunk, score };
	});

	scored.sort((a, b) => b.score - a.score);
	const top = scored.filter((s) => s.score > 0).slice(0, topK).map((s) => s.chunk);
	return top.length > 0 ? top : chunks.slice(0, 3);
}

export const POST: APIRoute = async ({ request }) => {
	const apiKey = import.meta.env.GROQ_API_KEY || process.env.GROQ_API_KEY;
	if (!apiKey) {
		return new Response(
			JSON.stringify({ error: 'Chưa cấu hình GROQ_API_KEY trong file .env.' }),
			{ status: 500, headers: { 'Content-Type': 'application/json' } },
		);
	}

	let body: { question?: string; history?: Array<{ role: 'user' | 'assistant'; content: string }> };
	try {
		body = await request.json();
	} catch {
		return new Response(JSON.stringify({ error: 'Dữ liệu gửi lên không hợp lệ.' }), {
			status: 400,
			headers: { 'Content-Type': 'application/json' },
		});
	}

	const question = (body.question ?? '').trim();
	if (!question) {
		return new Response(JSON.stringify({ error: 'Vui lòng nhập câu hỏi.' }), {
			status: 400,
			headers: { 'Content-Type': 'application/json' },
		});
	}

	const relevantChunks = retrieveTopChunks(question, 4);
	const contextText = relevantChunks
		.map(
			(c, i) =>
				`[Tài liệu ${i + 1}: ${c.title} (${c.url})]\n${c.content}`,
		)
		.join('\n\n');

	const systemPrompt = `Bạn là Trợ lý AI hướng dẫn sử dụng phần mềm Kế toán & Bán hàng FinDesk.
Nhiệm vụ của bạn là trả lời câu hỏi của người dùng (chủ cửa hàng, kế toán, thu ngân, thủ kho) một cách:
- Dễ hiểu, thân thiện, thực tế, tránh thuật ngữ lập trình phức tạp.
- Trình bày rõ ràng theo từng bước (1, 2, 3...) hoặc gạch đầu dòng ngắn gọn.
- Chỉ dựa trên tài liệu được cung cấp bên dưới. Nếu tài liệu không đề cập, hãy nói rõ và gợi ý người dùng liên hệ quản trị viên.

TÀI LIỆU THAM KHẢO:
${contextText}`;

	const history = Array.isArray(body.history) ? body.history.slice(-6) : [];
	const messages = [
		{ role: 'system', content: systemPrompt },
		...history.map((m) => ({
			role: m.role === 'assistant' ? 'assistant' : 'user',
			content: String(m.content ?? '').slice(0, 1500),
		})),
		{ role: 'user', content: question },
	];

	try {
		const groqRes = await fetch('https://api.groq.com/openai/v1/chat/completions', {
			method: 'POST',
			headers: {
				'Content-Type': 'application/json',
				Authorization: `Bearer ${apiKey}`,
			},
			body: JSON.stringify({
				model: 'openai/gpt-oss-120b',
				messages,
				temperature: 0.4,
				max_completion_tokens: 1024,
				top_p: 1,
				stream: false,
				reasoning_effort: 'medium',
			}),
		});

		if (!groqRes.ok) {
			const errText = await groqRes.text();
			return new Response(
				JSON.stringify({ error: `Lỗi từ Groq API (${groqRes.status}): ${errText}` }),
				{ status: 502, headers: { 'Content-Type': 'application/json' } },
			);
		}

		const data = await groqRes.json();
		const answer =
			data?.choices?.[0]?.message?.content?.trim() ||
			'Xin lỗi, mình chưa tạo được câu trả lời. Bạn thử hỏi lại nhé.';

		return new Response(
			JSON.stringify({
				answer,
				sources: relevantChunks.map((c) => ({ title: c.title, url: c.url })),
			}),
			{ status: 200, headers: { 'Content-Type': 'application/json' } },
		);
	} catch (err) {
		return new Response(
			JSON.stringify({
				error: `Không thể kết nối Groq API: ${err instanceof Error ? err.message : 'Lỗi mạng'}`,
			}),
			{ status: 500, headers: { 'Content-Type': 'application/json' } },
		);
	}
};
