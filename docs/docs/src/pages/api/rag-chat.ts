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

interface ModelCandidate {
	id: string;
	supportsReasoningEffort: boolean;
}

const MODEL_FALLBACK_CHAIN: ModelCandidate[] = [
	{ id: 'openai/gpt-oss-120b', supportsReasoningEffort: true },
	{ id: 'qwen/qwen3.8-27b', supportsReasoningEffort: true },
	{ id: 'openai/gpt-oss-20b', supportsReasoningEffort: true },
	{ id: 'allam-2-7b', supportsReasoningEffort: false },
];

// Ghi nhớ tạm thời các model vừa bị 429/5xx để bỏ qua ngay trong thời gian chờ hồi quota
const modelCooldownUntil = new Map<string, number>();

function parseRetryAfterMs(retryAfterHeader: string | null): number {
	if (!retryAfterHeader) return 60_000;
	const seconds = Number(retryAfterHeader);
	if (Number.isFinite(seconds) && seconds > 0) {
		return Math.min(Math.max(seconds * 1000, 5_000), 300_000);
	}
	return 60_000;
}

function isRetryableStatus(status: number): boolean {
	return status === 429 || status === 408 || status === 500 || status === 502 || status === 503 || status === 504;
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

function retrieveTopChunks(query: string, topK = 3): KnowledgeChunk[] {
	const normQuery = normalizeVi(query);
	const tokens = normQuery.split(' ').filter((t) => t.length >= 2);
	const chunks = knowledgeBase as KnowledgeChunk[];

	const scored = chunks.map((chunk) => {
		const normTitle = normalizeVi(chunk.title);
		const normContent = normalizeVi(chunk.content);
		const normKeywords = chunk.keywords.map(normalizeVi);

		let score = 0;
		for (const kw of normKeywords) {
			if (normQuery.includes(kw)) score += 8;
		}
		for (const tok of tokens) {
			if (normTitle.includes(tok)) score += 3.5;
			if (normKeywords.some((k) => k.includes(tok))) score += 2.5;
			if (normContent.includes(tok)) score += 1;
		}
		return { chunk, score };
	});

	scored.sort((a, b) => b.score - a.score);
	const maxScore = scored[0]?.score ?? 0;
	if (maxScore <= 0) {
		return chunks.slice(0, 2);
	}

	const threshold = Math.max(3, maxScore * 0.45);
	const filtered = scored
		.filter((s) => s.score >= threshold)
		.slice(0, topK)
		.map((s) => s.chunk);

	const seenUrls = new Set<string>();
	return filtered.filter((c) => {
		if (seenUrls.has(c.url)) return false;
		seenUrls.add(c.url);
		return true;
	});
}

async function callGroqModel(
	candidate: ModelCandidate,
	apiKey: string,
	messages: Array<{ role: string; content: string }>,
): Promise<{ ok: true; answer: string; model: string } | { ok: false; status: number; retryable: boolean; retryAfterMs: number; message: string }> {
	const payload: Record<string, unknown> = {
		model: candidate.id,
		messages,
		temperature: 0.3,
		max_completion_tokens: 2048,
		top_p: 1,
		stream: false,
	};
	if (candidate.supportsReasoningEffort) {
		payload.reasoning_effort = 'low';
	}

	const controller = new AbortController();
	const timer = setTimeout(() => controller.abort(), 20_000);

	try {
		const res = await fetch('https://api.groq.com/openai/v1/chat/completions', {
			method: 'POST',
			headers: {
				'Content-Type': 'application/json',
				Authorization: `Bearer ${apiKey}`,
			},
			body: JSON.stringify(payload),
			signal: controller.signal,
		});

		if (!res.ok) {
			const errText = await res.text().catch(() => '');
			return {
				ok: false,
				status: res.status,
				retryable: isRetryableStatus(res.status),
				retryAfterMs: parseRetryAfterMs(res.headers.get('retry-after')),
				message: errText || `HTTP ${res.status}`,
			};
		}

		const data = await res.json();
		const answer = data?.choices?.[0]?.message?.content?.trim();
		if (!answer) {
			return {
				ok: false,
				status: 502,
				retryable: true,
				retryAfterMs: 10_000,
				message: 'Empty completion content',
			};
		}

		return { ok: true, answer, model: candidate.id };
	} catch (err) {
		return {
			ok: false,
			status: 504,
			retryable: true,
			retryAfterMs: 15_000,
			message: err instanceof Error ? err.message : 'Network error',
		};
	} finally {
		clearTimeout(timer);
	}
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

	const relevantChunks = retrieveTopChunks(question, 3);
	const contextText = relevantChunks
		.map((c, i) => `[Tài liệu ${i + 1}: ${c.title}]\n${c.content}`)
		.join('\n\n');

	const systemPrompt = `Bạn là Trợ lý AI hướng dẫn sử dụng phần mềm Kế toán & Bán hàng FinDesk dành cho người dùng cuối (chủ cửa hàng, kế toán, thu ngân, thủ kho).

Quy tắc trả lời BẮT BUỘC:
1. Trình bày NGẮN GỌN, RÕ RÀNG, dễ đọc trong khung chat nhỏ.
2. Chỉ dùng định dạng đơn giản: tiêu đề nhỏ (###), danh sách đánh số (1. 2. 3.), gạch đầu dòng (-) và **in đậm** tên nút bấm hoặc mục menu.
3. KHÔNG dùng bảng Markdown (|...|), KHÔNG dùng đường kẻ ngang (---), KHÔNG lặp lại tóm tắt dài dòng ở cuối.
4. Tránh thuật ngữ lập trình phức tạp; giải thích bằng ngôn ngữ thao tác thực tế trên phần mềm.
5. Chỉ trả lời dựa trên TÀI LIỆU THAM KHẢO dưới đây. Nếu thiếu thông tin, nói rõ và gợi ý liên hệ quản trị viên.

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

	const now = Date.now();
	const activeModels = MODEL_FALLBACK_CHAIN.filter(
		(m) => (modelCooldownUntil.get(m.id) ?? 0) <= now,
	);
	// Nếu tất cả đều đang cooldown, thử lại toàn bộ từ đầu theo thứ tự ưu tiên
	const candidates = activeModels.length > 0 ? activeModels : MODEL_FALLBACK_CHAIN;

	let lastErrorStatus = 502;
	let lastErrorMsg = '';

	for (const candidate of candidates) {
		const result = await callGroqModel(candidate, apiKey, messages);
		if (result.ok) {
			return new Response(
				JSON.stringify({
					answer: result.answer,
					model: result.model,
					sources: relevantChunks.map((c) => ({ title: c.title, url: c.url })),
				}),
				{ status: 200, headers: { 'Content-Type': 'application/json' } },
			);
		}

		lastErrorStatus = result.status;
		lastErrorMsg = result.message;

		if (result.retryable) {
			modelCooldownUntil.set(candidate.id, Date.now() + result.retryAfterMs);
			console.warn(
				`[RAG Fallback] Model ${candidate.id} failed (${result.status}), cooling down ${Math.round(result.retryAfterMs / 1000)}s`,
			);
			continue;
		}

		// Lỗi không phải rate-limit/server (ví dụ 401 key sai) -> dừng ngay
		break;
	}

	const userFriendlyError =
		lastErrorStatus === 429
			? 'Hệ thống AI đang có nhiều người hỏi cùng lúc, bạn vui lòng thử lại sau vài giây nhé.'
			: `Không thể nhận phản hồi từ trợ lý AI (${lastErrorStatus}): ${lastErrorMsg}`;

	return new Response(JSON.stringify({ error: userFriendlyError }), {
		status: lastErrorStatus === 429 ? 429 : 502,
		headers: { 'Content-Type': 'application/json' },
	});
};
