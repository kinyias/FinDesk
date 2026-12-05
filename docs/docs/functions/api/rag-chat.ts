import { handleRagChatRequest } from '../../src/lib/ragHandler';

interface Env {
	GROQ_API_KEY?: string;
}

export const onRequestPost = async (context: { request: Request; env: Env }): Promise<Response> => {
	return handleRagChatRequest(context.request, context.env.GROQ_API_KEY);
};
